using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace MakingOfWinter
{
    [ExecuteAlways]
    public sealed class MayaTakePlayer : MonoBehaviour
    {
        public GameObject fallbackMap;
        public MayaTakeAsset editorPreview;
        public int editorPreviewFrame;
        public bool keepFallbackInGaps;
        public WinterEnvironmentMotion environment;
        public bool independentMap;
        public WinterEditableCast editableCast;
        public bool controlsEditorModels;
        [Tooltip("Rendering layers added to the characters of each take, e.g. so a character-only light reaches them.")]
        public uint characterRenderingLayers;
        [Tooltip("Top-level take groups whose name contains one of these are characters.")]
        public string[] characterGroupKeywords = { "Vanellope", "Adorabeezle" };

        private struct Surface
        {
            public Mesh mesh;
            public MeshRenderer renderer;
            public Vector3[] vertices;
            public Vector3[] normals;
            public int vertexCount;
            public bool excludeFromRender;
        }

        private MayaTakeAsset playing;
        private FileStream sampleFile;
        private BinaryReader fileReader;
        private long[] frameOffsets;
        private byte[] compressedBytes;
        private byte[] sampleBytes;
        private Surface[] surfaces;
        private (GameObject model, AnimationClip clip)[] fbxActors;
        private string[] fbxPaths;
        private MayaActorTiming[] actorTiming;
        private readonly Dictionary<int, ActorPose> firstPoses = new();

        /// <summary>Per-character speed and looping for the FBX take about to be sampled.</summary>
        public void SetActorTiming(MayaActorTiming[] timing)
        {
            if (timing == actorTiming)
                return;
            actorTiming = timing;
            lastFrame = -1;
        }

        private void SampleActor(int index, float seconds, float framesPerSecond)
        {
            var (model, clip) = fbxActors[index];
            MayaActorTiming timing = default;
            bool timed = false;
            if (actorTiming != null && fbxPaths != null)
                foreach (var candidate in actorTiming)
                    if (!string.IsNullOrEmpty(candidate.actor) && fbxPaths[index].Contains(candidate.actor))
                    {
                        timing = candidate;
                        timed = true;
                        break;
                    }
            if (!timed)
            {
                clip.SampleAnimation(model, Mathf.Min(seconds, clip.length));
                return;
            }
            float frame = seconds * framesPerSecond * Mathf.Max(timing.speed, .01f);
            if (!timing.loop)
            {
                clip.SampleAnimation(model, Mathf.Min(frame / framesPerSecond, clip.length));
                return;
            }
            float end = Mathf.Min(timing.loopEnd, clip.length * framesPerSecond);
            frame = Mathf.Repeat(frame, end);
            clip.SampleAnimation(model, frame / framesPerSecond);
            float fade = Mathf.Min(timing.crossfade, end * .5f);
            if (fade <= 0 || frame < end - fade)
                return;
            // Ease into the first pose over the loop's last frames, so it starts again without a jump.
            if (!firstPoses.TryGetValue(index, out var first))
            {
                var current = ActorPose.Capture(model);
                clip.SampleAnimation(model, 0);
                firstPoses[index] = first = ActorPose.Capture(model);
                current.Apply(model, null, 0);
            }
            float weight = Mathf.SmoothStep(0, 1, (frame - (end - fade)) / fade);
            ActorPose.Capture(model).Apply(model, first, weight);
        }

        // The local transforms and blend shape weights of one character.
        private sealed class ActorPose
        {
            private Transform[] nodes;
            private Vector3[] positions;
            private Quaternion[] rotations;
            private Vector3[] scales;
            private SkinnedMeshRenderer[] skins;
            private float[][] weights;

            public static ActorPose Capture(GameObject model)
            {
                var pose = new ActorPose { nodes = model.GetComponentsInChildren<Transform>(), skins = model.GetComponentsInChildren<SkinnedMeshRenderer>() };
                pose.positions = pose.nodes.Select(n => n.localPosition).ToArray();
                pose.rotations = pose.nodes.Select(n => n.localRotation).ToArray();
                pose.scales = pose.nodes.Select(n => n.localScale).ToArray();
                pose.weights = pose.skins.Select(s => Enumerable.Range(0, s.sharedMesh != null ? s.sharedMesh.blendShapeCount : 0)
                    .Select(s.GetBlendShapeWeight).ToArray()).ToArray();
                return pose;
            }

            // Sets this pose, blended toward other by weight.
            public void Apply(GameObject model, ActorPose other, float weight)
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    bool blend = other != null && i < other.nodes.Length;
                    nodes[i].localPosition = blend ? Vector3.Lerp(positions[i], other.positions[i], weight) : positions[i];
                    nodes[i].localRotation = blend ? Quaternion.Slerp(rotations[i], other.rotations[i], weight) : rotations[i];
                    nodes[i].localScale = blend ? Vector3.Lerp(scales[i], other.scales[i], weight) : scales[i];
                }
                for (int s = 0; s < skins.Length; s++)
                    for (int w = 0; w < weights[s].Length; w++)
                    {
                        bool blend = other != null && s < other.weights.Length && w < other.weights[s].Length;
                        skins[s].SetBlendShapeWeight(w, blend ? Mathf.Lerp(weights[s][w], other.weights[s][w], weight) : weights[s][w]);
                    }
            }
        }
        private GameObject visibleTake;
        private PlayableGraph previewGraph;
        private bool previewingTimeline;
        private int lastFrame = -1;
        private float lastSmoothing;
        private int lastRadius;
        private bool[] shown;
        private Vector3[][] sumVertices, sumNormals;
        private float[] sumWeights;
        private readonly Dictionary<int, DecodedFrame> decodedFrames = new();
        private readonly HashSet<string> coveredSkin = new();
        private bool scalpsTrimmed;
        // How far over a scalp (a fraction of its size) hair still counts as covering it.
        private const float ScalpCoverReach = .35f;
        // How far each scalp is sunk into the head (a fraction of its size), so hair that brushes it in motion stays in front.
        public static float ScalpSinkOfSize = .01f;
        private float[] scalpSink;
        // How far each eyeball (iris and eye white) is sunk into the head (a fraction of its size), so the eye white
        // stays behind the eyelid where the lid's skin dips onto the eyeball (Vanellope's left eye in take 21, ~frame 1194-1198).
        public static float EyeSinkOfSize = .006f;
        private readonly List<Mesh> trimmedMeshes = new();
        private readonly Dictionary<string, (Transform transform, Vector3 position, Quaternion rotation)> placed = new();
        private readonly List<CastTarget> castTargets = new();

        private sealed class CastTarget
        {
            public Transform node;
            public WinterEditableCast.Actor actor;
            public Vector3 position;
            public Quaternion rotation;
        }

        public GameObject VisibleTake => visibleTake;

        public bool TryGetPlacementOrigin(string path, out Vector3 position, out Quaternion rotation)
        {
            bool found = placed.TryGetValue(path, out var state) && state.transform != null;
            position = found ? state.position : default;
            rotation = found ? state.rotation : Quaternion.identity;
            return found;
        }

        private void OnEnable()
        {
            ShowEditorPreview();
        }

        private void OnDisable()
        {
            previewingTimeline = false;
            Clear();
        }

        private void Update()
        {
            if (previewingTimeline && !previewGraph.IsValid())
                RefreshEditorPreview();
        }

        public void BeginTimelineSample(PlayableGraph graph)
        {
            previewGraph = graph;
            previewingTimeline = true;
            ShowWorkspaceModels(false);
        }

        public void ShowEditorPreview()
        {
            if (!Application.isPlaying && isActiveAndEnabled && editorPreview != null)
            {
                ShowWorkspaceModels(false);
                Sample(editorPreview, editorPreviewFrame);
                ApplyActorControls();
            }
        }

        public void RefreshEditorPreview()
        {
            previewingTimeline = false;
            Clear();
            if (editorPreview != null)
                ShowEditorPreview();
            else
            {
                ShowGap();
                ShowWorkspaceModels(!Application.isPlaying);
            }
            SampleEnvironment();
        }

        public void ShowWorkspaceModels(bool visible)
        {
            if (controlsEditorModels && editableCast != null)
                editableCast.ShowModels(visible);
        }

        public void SampleEnvironment()
        {
            if (environment == null)
                return;
            environment.Sample(fallbackMap != null && fallbackMap.activeSelf ? fallbackMap : visibleTake);
        }

        public void Sample(MayaTakeAsset take, int frame) => Sample(take, frame, null);

        /// <summary>Shows one frame of a take; inside a smoothing span the frames around it are blended in, so jerky motion reads smoothly.</summary>
        public void Sample(MayaTakeAsset take, int frame, MayaSmoothing[] smoothing)
        {
            if (take == null || take.layout == null || take.frameCount == 0)
                return;
            RestoreActorControls();
            if (take != playing || visibleTake == null)
                Open(take);
            frame = Mathf.Clamp(frame, 0, take.frameCount - 1);
            float amount = SmoothingAt(smoothing, frame, out int radius);
            if (frame == lastFrame && Mathf.Approximately(amount, lastSmoothing) && radius == lastRadius)
                return;

            if (fbxActors != null)
            {
                float seconds = frame / take.framesPerSecond;
                for (int index = 0; index < fbxActors.Length; index++)
                    SampleActor(index, seconds, take.framesPerSecond);
            }
            if (sampleFile == null)
            {
                if (!scalpsTrimmed)
                {
                    scalpsTrimmed = true;
                    TrimBareFbxScalps();
                    SinkFbxEyes();
                }
                lastFrame = frame;
                return;
            }

            if (shown == null || shown.Length != surfaces.Length)
                shown = new bool[surfaces.Length];
            if (amount > 0)
            {
                // Frames around a smoothing span are decoded once and kept, so playback only decodes the newest one.
                var centre = Decoded(take, frame);
                for (int index = 0; index < surfaces.Length; index++)
                {
                    shown[index] = centre.shown[index];
                    if (centre.vertices[index] == null)
                        continue;
                    System.Array.Copy(centre.vertices[index], surfaces[index].vertices, surfaces[index].vertices.Length);
                    System.Array.Copy(centre.normals[index], surfaces[index].normals, surfaces[index].normals.Length);
                }
                Smooth(take, frame, radius, amount);
            }
            else
            {
                Decode(take, frame, surfaces.Select(s => s.vertices).ToArray(), surfaces.Select(s => s.normals).ToArray(), shown);
                Prefetch(take, frame, smoothing);
            }
            if (!scalpsTrimmed)
            {
                scalpsTrimmed = true;
                TrimBareScalps();
            }
            for (int index = 0; index < surfaces.Length; index++)
            {
                var surface = surfaces[index];
                if (surface.renderer != null)
                    surface.renderer.enabled = shown[index] && !surface.excludeFromRender;
                if (!shown[index] || surface.excludeFromRender)
                    continue;
                if (scalpSink != null && scalpSink[index] > 0)
                    Sink(surface.vertices, surface.normals, scalpSink[index]);
                surface.mesh.SetVertices(surface.vertices);
                surface.mesh.SetNormals(surface.normals);
                surface.mesh.RecalculateBounds();
            }
            lastFrame = frame;
            lastSmoothing = amount;
            lastRadius = radius;
        }

        // Just before a smoothing span, decode one of its first frames per call, so entering it costs no more than any other frame.
        private void Prefetch(MayaTakeAsset take, int frame, MayaSmoothing[] spans)
        {
            if (spans == null)
                return;
            foreach (var span in spans)
            {
                if (span.radius < 1 || frame >= span.from || frame < span.from - 3 * span.radius - 2)
                    continue;
                for (int other = Mathf.Max(0, span.from - span.radius); other <= Mathf.Min(take.frameCount - 1, span.from + 1 + span.radius); other++)
                    if (!decodedFrames.ContainsKey(other))
                    {
                        Decoded(take, other);
                        return;
                    }
            }
        }

        /// <summary>
        /// Drops the skin triangles that clothes cover on the take's first frame, so the skin cannot poke through
        /// them later in the take. Skin counts as covered where a short ray out along its normal hits the clothes.
        /// </summary>
        /// <summary>Hides or shows every scalp of the visible take.</summary>
        public void HideScalps(bool hide)
        {
            if (visibleTake == null)
                return;
            foreach (var renderer in visibleTake.GetComponentsInChildren<Renderer>(true))
                if (renderer.name.IndexOf("scalp", System.StringComparison.OrdinalIgnoreCase) >= 0 && renderer.forceRenderingOff != hide)
                    renderer.forceRenderingOff = hide;
        }

        public void HideCoveredSkin(MayaCoveredSkin[] coverings)
        {
            if (coverings == null || coverings.Length == 0 || visibleTake == null || playing == null)
                return;
            foreach (var covering in coverings)
            {
                if (string.IsNullOrEmpty(covering.skin) || !coveredSkin.Add(covering.skin))
                    continue;
                var skin = Find<SkinnedMeshRenderer>(covering.skin);
                var clothes = (covering.clothes ?? System.Array.Empty<string>()).Select(Find<SkinnedMeshRenderer>).Where(c => c != null).ToArray();
                if (skin == null || skin.sharedMesh == null || clothes.Length == 0)
                    continue;
                string key = playing.name + "|covered|" + covering.skin + "|" + covering.reach;
                if (!TryMarks(key, out var covered))
                {
                    int current = Mathf.Max(lastFrame, 0);
                    SampleFbx(0);
                    bareMarks[key] = covered = CoveredSkin(skin, clothes, covering.reach);
                    SampleFbx(current);
                }
                if (covered == null)
                    continue;
                var trimmed = Object.Instantiate(skin.sharedMesh);
                trimmed.name = skin.sharedMesh.name + " (covered skin hidden)";
                trimmed.hideFlags = HideFlags.DontSave;
                DropTriangles(trimmed, covered);
                trimmedMeshes.Add(trimmed);
                skin.sharedMesh = trimmed;
            }
        }

        private T Find<T>(string path) where T : Component
        {
            var node = string.IsNullOrEmpty(path) ? null : visibleTake.transform.Find(path);
            return node != null ? node.GetComponent<T>() : null;
        }

        private void SampleFbx(int frame)
        {
            if (fbxActors == null)
                return;
            foreach (var actor in fbxActors)
                actor.clip.SampleAnimation(actor.model, Mathf.Min(frame / playing.framesPerSecond, actor.clip.length));
        }

        // Which skin vertices the clothes cover, or null when none are.
        private static bool[] CoveredSkin(SkinnedMeshRenderer skin, SkinnedMeshRenderer[] clothes, float reach)
        {
            var baked = new Mesh();
            try
            {
                // Clothes triangles in world space.
                var corners = new List<Vector3>();
                foreach (var cloth in clothes)
                {
                    cloth.BakeMesh(baked, true);
                    var toWorld = Matrix4x4.TRS(cloth.transform.position, cloth.transform.rotation, Vector3.one);
                    var clothVertices = baked.vertices;
                    var triangles = baked.triangles;
                    for (int i = 0; i < triangles.Length; i++)
                        corners.Add(toWorld.MultiplyPoint3x4(clothVertices[triangles[i]]));
                }
                skin.BakeMesh(baked, true);
                var skinToWorld = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
                var vertices = baked.vertices;
                var normals = baked.normals;
                var points = new Vector3[vertices.Length];
                var directions = new Vector3[vertices.Length];
                for (int v = 0; v < vertices.Length; v++)
                {
                    points[v] = skinToWorld.MultiplyPoint3x4(vertices[v]);
                    directions[v] = skinToWorld.MultiplyVector(normals[v]).normalized;
                }
                var covered = Covered(points, directions, corners, reach, out int coveredCount);
                return coveredCount == 0 ? null : covered;
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        /// <summary>Marks the points whose ray out along its direction meets one of the triangles within reach.</summary>
        private static bool[] Covered(Vector3[] points, Vector3[] directions, List<Vector3> corners, float reach, out int count,
            List<Vector2> cornerUvs = null, List<AlphaMap> triangleAlpha = null)
        {
            // Bucket the triangles by the cells their corners fall in, so each ray only tests the ones along its path.
            float cell = Mathf.Max(reach * .25f, 1e-4f);
            var grid = new Dictionary<Vector3Int, List<int>>();
            for (int t = 0; t < corners.Count; t += 3)
            {
                var a = Cell(corners[t], cell);
                var b = Cell(corners[t + 1], cell);
                var c = Cell(corners[t + 2], cell);
                Add(grid, a, t);
                if (b != a)
                    Add(grid, b, t);
                if (c != a && c != b)
                    Add(grid, c, t);
            }
            var tested = new int[corners.Count / 3];
            var keys = new HashSet<Vector3Int>();
            var covered = new bool[points.Length];
            count = 0;
            float length = reach * 1.1f;
            int steps = Mathf.CeilToInt(length / cell) + 1;
            for (int v = 0; v < points.Length; v++)
            {
                var direction = directions[v];
                // Start a little inside, so a cover lying right on the surface still counts.
                var origin = points[v] - direction * (reach * .1f);
                keys.Clear();
                for (int step = 0; step <= steps; step++)
                {
                    var center = Cell(origin + direction * Mathf.Min(step * cell, length), cell);
                    for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        keys.Add(center + new Vector3Int(x, y, z));
                }
                foreach (var key in keys)
                {
                    if (!grid.TryGetValue(key, out var list))
                        continue;
                    foreach (int t in list)
                    {
                        if (tested[t / 3] == v + 1)
                            continue;
                        tested[t / 3] = v + 1;
                        if (Hits(origin, direction, length, corners[t], corners[t + 1], corners[t + 2], out float u, out float w) &&
                            Solid(t, u, w, cornerUvs, triangleAlpha))
                        {
                            covered[v] = true;
                            break;
                        }
                    }
                    if (covered[v])
                    {
                        count++;
                        break;
                    }
                }
            }
            return covered;
        }

        private static void Add(Dictionary<Vector3Int, List<int>> grid, Vector3Int key, int triangle)
        {
            if (!grid.TryGetValue(key, out var list))
                grid[key] = list = new List<int>();
            list.Add(triangle);
        }

        // Removes every triangle with at least the given number of its corners marked.
        private static void DropTriangles(Mesh mesh, bool[] marked, int corners = 2)
        {
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                var triangles = mesh.GetTriangles(sub);
                var kept = new List<int>(triangles.Length);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int hits = (marked[triangles[i]] ? 1 : 0) + (marked[triangles[i + 1]] ? 1 : 0) + (marked[triangles[i + 2]] ? 1 : 0);
                    if (hits >= corners)
                        continue;
                    kept.Add(triangles[i]);
                    kept.Add(triangles[i + 1]);
                    kept.Add(triangles[i + 2]);
                }
                mesh.SetTriangles(kept, sub, false);
            }
        }

        /// <summary>
        /// A scalp only fills the gaps between hair strands; where no hair is over it (the nape, the hairline) it lies
        /// almost on the skin and flickers through it in dark patches. Drops those parts of every scalp in the take.
        /// </summary>
        private void TrimBareScalps()
        {
            for (int index = 0; index < surfaces.Length; index++)
            {
                var scalp = surfaces[index];
                if (scalp.renderer == null || scalp.vertices == null || !shown[index] ||
                    scalp.renderer.name.IndexOf("scalp", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string key = playing.name + "|bare|" + scalp.renderer.name;
                if (!TryMarks(key, out var bare))
                    bareMarks[key] = bare = BareScalp(index);
                if (bare == null)
                    continue;
                // Any corner out from under the hair is enough: those edge triangles stick out past the strands as dark shards.
                DropTriangles(scalp.mesh, bare, 1);
                scalpSink ??= new float[surfaces.Length];
                scalpSink[index] = scalp.mesh.bounds.size.magnitude * ScalpSinkOfSize;
            }
        }

        // Which vertices of scalp surface index have no hair over them, or null without hair to measure by.
        private bool[] BareScalp(int index)
        {
            {
                var scalp = surfaces[index];
                string character = scalp.renderer.name.Split(':')[0];
                var corners = new List<Vector3>();
                var cornerUvs = new List<Vector2>();
                var triangleAlpha = new List<AlphaMap>();
                for (int other = 0; other < surfaces.Length; other++)
                {
                    var hair = surfaces[other];
                    if (hair.renderer == null || hair.vertices == null || !shown[other] ||
                        !hair.renderer.name.StartsWith(character + ":", System.StringComparison.Ordinal) ||
                        hair.renderer.name.IndexOf("hair", System.StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var toWorld = hair.renderer.transform.localToWorldMatrix;
                    AddCover(hair.mesh, hair.vertices, toWorld, hair.renderer.sharedMaterials, corners, cornerUvs, triangleAlpha);
                }
                if (corners.Count == 0)
                    return null;
                var scalpToWorld = scalp.renderer.transform.localToWorldMatrix;
                var points = new Vector3[scalp.vertices.Length];
                var directions = new Vector3[scalp.vertices.Length];
                for (int v = 0; v < points.Length; v++)
                {
                    points[v] = scalpToWorld.MultiplyPoint3x4(scalp.vertices[v]);
                    directions[v] = scalpToWorld.MultiplyVector(scalp.normals[v]).normalized;
                }
                float reach = scalp.mesh.bounds.size.magnitude * scalpToWorld.lossyScale.x * ScalpCoverReach;
                var underHair = Covered(points, directions, corners, reach, out _, cornerUvs, triangleAlpha);
                for (int v = 0; v < underHair.Length; v++)
                    underHair[v] = !underHair[v];
                return underHair;
            }
        }

        /// <summary>The same as TrimBareScalps, for the skinned scalps of FBX takes, measured on the current frame.</summary>
        private void TrimBareFbxScalps()
        {
            var skinned = visibleTake.GetComponentsInChildren<SkinnedMeshRenderer>();
            var baked = new Mesh();
            try
            {
                foreach (var scalp in skinned)
                {
                    if (scalp.sharedMesh == null || scalp.name.IndexOf("scalp", System.StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    string key = playing.name + "|bare|" + scalp.name;
                    if (!TryMarks(key, out var bare))
                        bareMarks[key] = bare = BareFbxScalp(scalp, skinned, baked);
                    if (bare == null)
                        continue;
                    var trimmed = Object.Instantiate(scalp.sharedMesh);
                    trimmed.name = scalp.sharedMesh.name + " (bare scalp hidden)";
                    trimmed.hideFlags = HideFlags.DontSave;
                    DropTriangles(trimmed, bare, 1);
                    var restVertices = trimmed.vertices;
                    Sink(restVertices, trimmed.normals, trimmed.bounds.size.magnitude * ScalpSinkOfSize);
                    trimmed.SetVertices(restVertices);
                    trimmedMeshes.Add(trimmed);
                    scalp.sharedMesh = trimmed;
                }
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        /// <summary>Sinks the eyeballs of FBX takes a little into the head, so the eye white never pokes out through the eyelid.</summary>
        private void SinkFbxEyes()
        {
            if (EyeSinkOfSize <= 0)
                return;
            foreach (var eye in visibleTake.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (eye.sharedMesh == null || !eye.name.EndsWith("_iris", System.StringComparison.OrdinalIgnoreCase))
                    continue;
                var sunk = Object.Instantiate(eye.sharedMesh);
                sunk.name = eye.sharedMesh.name + " (sunk)";
                sunk.hideFlags = HideFlags.DontSave;
                var restVertices = sunk.vertices;
                Sink(restVertices, sunk.normals, sunk.bounds.size.magnitude * EyeSinkOfSize);
                sunk.SetVertices(restVertices);
                trimmedMeshes.Add(sunk);
                eye.sharedMesh = sunk;
            }
        }

        private bool[] BareFbxScalp(SkinnedMeshRenderer scalp, SkinnedMeshRenderer[] skinned, Mesh baked)
        {
            {
                {
                    string character = scalp.name.Split(':')[0];
                    var corners = new List<Vector3>();
                    var cornerUvs = new List<Vector2>();
                    var triangleAlpha = new List<AlphaMap>();
                    foreach (var hair in skinned)
                    {
                        if (hair == scalp || !hair.name.StartsWith(character + ":", System.StringComparison.Ordinal) ||
                            hair.name.IndexOf("hair", System.StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        hair.BakeMesh(baked, true);
                        var hairToWorld = Matrix4x4.TRS(hair.transform.position, hair.transform.rotation, Vector3.one);
                        AddCover(baked, baked.vertices, hairToWorld, hair.sharedMaterials, corners, cornerUvs, triangleAlpha);
                    }
                    if (corners.Count == 0)
                        return null;
                    scalp.BakeMesh(baked, true);
                    var toWorld = Matrix4x4.TRS(scalp.transform.position, scalp.transform.rotation, Vector3.one);
                    var vertices = baked.vertices;
                    var normals = baked.normals;
                    var points = new Vector3[vertices.Length];
                    var directions = new Vector3[vertices.Length];
                    for (int v = 0; v < vertices.Length; v++)
                    {
                        points[v] = toWorld.MultiplyPoint3x4(vertices[v]);
                        directions[v] = toWorld.MultiplyVector(normals[v]).normalized;
                    }
                    baked.RecalculateBounds(); // BakeMesh leaves the bounds empty
                    var underHair = Covered(points, directions, corners, baked.bounds.size.magnitude * ScalpCoverReach, out _, cornerUvs, triangleAlpha);
                    for (int v = 0; v < underHair.Length; v++)
                        underHair[v] = !underHair[v];
                    return underHair;
                }
            }
        }

        // Adds a cover's triangles in world space, with their UVs and the cutout of their material.
        private void AddCover(Mesh mesh, Vector3[] vertices, Matrix4x4 toWorld, Material[] materials,
            List<Vector3> corners, List<Vector2> cornerUvs, List<AlphaMap> triangleAlpha)
        {
            var uvs = new List<Vector2>();
            mesh.GetUVs(0, uvs);
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                var alpha = uvs.Count == vertices.Length && sub < materials.Length ? CutoutOf(materials[sub]) : null;
                var triangles = mesh.GetTriangles(sub);
                for (int i = 0; i < triangles.Length; i++)
                {
                    corners.Add(toWorld.MultiplyPoint3x4(vertices[triangles[i]]));
                    cornerUvs.Add(uvs.Count == vertices.Length ? uvs[triangles[i]] : Vector2.zero);
                    if (i % 3 == 0)
                        triangleAlpha.Add(alpha);
                }
            }
        }

        private readonly Dictionary<Material, AlphaMap> cutouts = new();
        // Vertex marks measured once per take and surface, so opening a take again does not stall playback.
        private static readonly Dictionary<string, bool[]> bareMarks = new();
        private static bool measureOnly;

        [Tooltip("Trims measured ahead in the editor (Making Of Winter ▸ Bake Take Trims), so playback never measures them.")]
        public MayaTrimBake trimBake;

        // Marks from this session, then from the bake; measuring is only the fallback for a take that was never baked.
        private bool TryMarks(string key, out bool[] marks)
        {
            if (bareMarks.TryGetValue(key, out marks))
                return true;
            if (!measureOnly && trimBake != null)
                foreach (var entry in trimBake.entries)
                    if (entry.key == key)
                    {
                        marks = entry.trims ? entry.marks : null;
                        bareMarks[key] = marks;
                        return true;
                    }
            return false;
        }

        /// <summary>Forgets every mark; with measureOnly, the bake is ignored too until called again without it.</summary>
        public static void ForgetMarks(bool measureOnly)
        {
            bareMarks.Clear();
            MayaTakePlayer.measureOnly = measureOnly;
        }

        public static IReadOnlyDictionary<string, bool[]> MeasuredMarks() => bareMarks;

        // The alpha a cutout material clips by, read back from the GPU so the texture need not be readable. Null when the material is solid.
        private AlphaMap CutoutOf(Material material)
        {
            if (material == null)
                return null;
            if (cutouts.TryGetValue(material, out var map))
                return map;
            Texture texture = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
            bool clips = material.HasProperty("_AlphaClip") && material.GetFloat("_AlphaClip") > .5f;
            if (texture != null && clips)
            {
                int width = Mathf.Min(texture.width, 1024), height = Mathf.Min(texture.height, 1024);
                var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var previous = RenderTexture.active;
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                var copy = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                map = new AlphaMap
                {
                    pixels = copy.GetPixels32(), width = width, height = height,
                    cutoff = material.HasProperty("_Cutoff") ? material.GetFloat("_Cutoff") : .5f,
                    scale = material.GetTextureScale("_BaseMap"), offset = material.GetTextureOffset("_BaseMap"),
                };
                Object.DestroyImmediate(copy);
            }
            cutouts[material] = map;
            return map;
        }

        private sealed class AlphaMap
        {
            public Color32[] pixels;
            public int width, height;
            public float cutoff;
            public Vector2 scale, offset;

            // Dense enough around uv that the gaps between strands are small; a lone strand does not hide what is under it.
            public bool Opaque(Vector2 uv)
            {
                uv = uv * scale + offset;
                int cx = (int)(Mathf.Repeat(uv.x, 1) * width), cy = (int)(Mathf.Repeat(uv.y, 1) * height);
                int radius = Mathf.Max(1, Mathf.Min(width, height) / 128);
                int solid = 0, total = 0;
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = ((cx + dx) % width + width) % width, y = ((cy + dy) % height + height) % height;
                    total++;
                    if (pixels[y * width + x].a / 255f >= cutoff)
                        solid++;
                }
                return solid >= total * DenseHair;
            }

            private const float DenseHair = .6f;
        }

        private static void Sink(Vector3[] vertices, Vector3[] normals, float distance)
        {
            for (int v = 0; v < vertices.Length; v++)
                vertices[v] -= normals[v] * distance;
        }

        private static Vector3Int Cell(Vector3 point, float size) =>
            new(Mathf.FloorToInt(point.x / size), Mathf.FloorToInt(point.y / size), Mathf.FloorToInt(point.z / size));

        // Whether the cover is drawn where the ray met triangle t, so a hair card counts only where a strand is.
        private static bool Solid(int t, float u, float w, List<Vector2> cornerUvs, List<AlphaMap> triangleAlpha)
        {
            var alpha = triangleAlpha?[t / 3];
            if (alpha == null || cornerUvs == null)
                return true;
            var uv = cornerUvs[t] * (1 - u - w) + cornerUvs[t + 1] * u + cornerUvs[t + 2] * w;
            return alpha.Opaque(uv);
        }

        private static bool Hits(Vector3 origin, Vector3 direction, float length, Vector3 a, Vector3 b, Vector3 c) =>
            Hits(origin, direction, length, a, b, c, out _, out _);

        // Möller–Trumbore, either side of the triangle.
        private static bool Hits(Vector3 origin, Vector3 direction, float length, Vector3 a, Vector3 b, Vector3 c, out float u, out float w)
        {
            u = w = 0;
            var ab = b - a;
            var ac = c - a;
            var p = Vector3.Cross(direction, ac);
            float det = Vector3.Dot(ab, p);
            if (det > -1e-8f && det < 1e-8f)
                return false;
            float inverse = 1 / det;
            var s = origin - a;
            u = Vector3.Dot(s, p) * inverse;
            if (u < 0 || u > 1)
                return false;
            var q = Vector3.Cross(s, ab);
            w = Vector3.Dot(direction, q) * inverse;
            if (w < 0 || u + w > 1)
                return false;
            float distance = Vector3.Dot(ac, q) * inverse;
            return distance >= 0 && distance <= length;
        }

        private static float SmoothingAt(MayaSmoothing[] spans, int frame, out int radius)
        {
            radius = 0;
            if (spans == null)
                return 0;
            foreach (var span in spans)
            {
                if (span.radius < 1 || frame <= span.from || frame >= span.to)
                    continue;
                radius = span.radius;
                // Ease in and out of the span so its edges do not jump.
                float edge = Mathf.Max(1, span.radius);
                return Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Min(frame - span.from, span.to - frame) / edge));
            }
            return 0;
        }

        private void Smooth(MayaTakeAsset take, int frame, int radius, float amount)
        {
            int count = surfaces.Length;
            if (sumVertices == null || sumVertices.Length != count)
            {
                sumVertices = new Vector3[count][];
                sumNormals = new Vector3[count][];
                sumWeights = new float[count];
                for (int index = 0; index < count; index++)
                {
                    int length = surfaces[index].vertices?.Length ?? 0;
                    sumVertices[index] = new Vector3[length];
                    sumNormals[index] = new Vector3[length];
                }
            }
            for (int index = 0; index < count; index++)
            {
                System.Array.Clear(sumVertices[index], 0, sumVertices[index].Length);
                System.Array.Clear(sumNormals[index], 0, sumNormals[index].Length);
                sumWeights[index] = 0;
            }
            float sigma = Mathf.Max(.5f, radius * .5f);
            for (int offset = -radius; offset <= radius; offset++)
            {
                int other = Mathf.Clamp(frame + offset, 0, take.frameCount - 1);
                float weight = Mathf.Exp(-offset * offset / (2 * sigma * sigma));
                var decoded = Decoded(take, other);
                for (int index = 0; index < count; index++)
                {
                    if (!shown[index] || !decoded.shown[index] || surfaces[index].excludeFromRender)
                        continue;
                    var vertices = decoded.vertices[index];
                    var normals = decoded.normals[index];
                    var sumV = sumVertices[index];
                    var sumN = sumNormals[index];
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        sumV[i] += vertices[i] * weight;
                        sumN[i] += normals[i] * weight;
                    }
                    sumWeights[index] += weight;
                }
            }
            for (int index = 0; index < count; index++)
            {
                if (sumWeights[index] <= 0)
                    continue;
                var vertices = surfaces[index].vertices;
                var normals = surfaces[index].normals;
                float inverse = 1 / sumWeights[index];
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i] = Vector3.Lerp(vertices[i], sumVertices[index][i] * inverse, amount);
                    normals[i] = Vector3.Lerp(normals[i], sumNormals[index][i] * inverse, amount).normalized;
                }
            }
        }

        private sealed class DecodedFrame
        {
            public Vector3[][] vertices, normals;
            public bool[] shown;
        }

        private DecodedFrame Decoded(MayaTakeAsset take, int frame)
        {
            if (decodedFrames.TryGetValue(frame, out var cached))
                return cached;
            var result = new DecodedFrame
            {
                vertices = new Vector3[surfaces.Length][],
                normals = new Vector3[surfaces.Length][],
                shown = new bool[surfaces.Length],
            };
            for (int index = 0; index < surfaces.Length; index++)
            {
                if (surfaces[index].vertices == null)
                    continue;
                result.vertices[index] = new Vector3[surfaces[index].vertices.Length];
                result.normals[index] = new Vector3[surfaces[index].normals.Length];
            }
            Decode(take, frame, result.vertices, result.normals, result.shown);
            decodedFrames[frame] = result;
            return result;
        }

        // Reads one frame of the cache into the given arrays; surfaces it hides are only marked.
        private void Decode(MayaTakeAsset take, int frame, Vector3[][] vertices, Vector3[][] normals, bool[] visibleSurfaces)
        {
            sampleFile.Position = frameOffsets[frame];
            int packedLength = fileReader.ReadInt32();
            int sampleLength = fileReader.ReadInt32();
            if (packedLength < 1 || sampleLength < 1 || packedLength > 64 * 1024 * 1024 || sampleLength > 64 * 1024 * 1024)
                throw new InvalidDataException($"Invalid frame size in {take.name}");
            Allocate(ref compressedBytes, packedLength);
            Allocate(ref sampleBytes, sampleLength);
            ReadExactly(sampleFile, compressedBytes, packedLength);
            using (var packed = new MemoryStream(compressedBytes, 0, packedLength, false))
            using (var unpack = new DeflateStream(packed, CompressionMode.Decompress))
                ReadExactly(unpack, sampleBytes, sampleLength);

            using (var stream = new MemoryStream(sampleBytes, 0, sampleLength, false))
            using (var sample = new BinaryReader(stream))
            {
                for (int s = 0; s < surfaces.Length; s++)
                {
                    var surface = surfaces[s];
                    bool visible = sample.ReadBoolean();
                    visibleSurfaces[s] = visible;
                    if (!visible)
                        continue;
                    if (surface.excludeFromRender)
                    {
                        stream.Position += 24 + 9 * surface.vertexCount;
                        continue;
                    }
                    var minimum = ReadVector(sample);
                    var step = ReadVector(sample);
                    var target = vertices[s];
                    for (int index = 0; index < target.Length; index++)
                    {
                        target[index] = new Vector3(
                            minimum.x + step.x * sample.ReadUInt16(),
                            minimum.y + step.y * sample.ReadUInt16(),
                            minimum.z + step.z * sample.ReadUInt16());
                    }
                    var targetNormals = normals[s];
                    for (int index = 0; index < targetNormals.Length; index++)
                        targetNormals[index] = new Vector3(sample.ReadSByte(), sample.ReadSByte(), sample.ReadSByte()) / 127f;
                }
                if (stream.Position != sampleLength)
                    throw new InvalidDataException($"Frame data does not match the Maya surfaces in {take.name}");
            }
        }

        private void AddCharacterRenderingLayers(Transform take)
        {
            if (characterRenderingLayers == 0 || characterGroupKeywords == null)
                return;
            foreach (Transform group in take)
            {
                bool character = false;
                foreach (var keyword in characterGroupKeywords)
                    character |= !string.IsNullOrEmpty(keyword) && group.name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!character)
                    continue;
                foreach (var renderer in group.GetComponentsInChildren<Renderer>(true))
                    renderer.renderingLayerMask |= characterRenderingLayers;
            }
        }

        private void Open(MayaTakeAsset take)
        {
            Clear();
            try
            {
                visibleTake = Instantiate(take.layout, transform, false);
                visibleTake.name = take.name;
                visibleTake.hideFlags = HideFlags.DontSave;
                AddCharacterRenderingLayers(visibleTake.transform);
                if (fallbackMap != null && !independentMap)
                    fallbackMap.SetActive(!take.containsMap);
                bool hasFrameCache = !string.IsNullOrEmpty(take.sampleFile);
                if (take.fbxActors is { Length: > 0 })
                    LoadFbxActors(take, registerCastTargets: !hasFrameCache);
                if (!hasFrameCache)
                {
                    if (fbxActors == null)
                        throw new InvalidDataException($"No animation source is assigned to {take.name}");
                    playing = take;
                    return;
                }

                var path = Path.Combine(Application.streamingAssetsPath, take.sampleFile);
                sampleFile = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                fileReader = new BinaryReader(sampleFile);
                if (new string(fileReader.ReadChars(4)) != "MT02" || fileReader.ReadInt32() != take.frameCount)
                    throw new InvalidDataException($"Maya frame cache does not match {take.name}");
                frameOffsets = new long[take.frameCount];
                for (int index = 0; index < frameOffsets.Length; index++)
                    frameOffsets[index] = fileReader.ReadInt64();

                var slots = visibleTake.GetComponentsInChildren<MayaSampleSurface>(true).OrderBy(item => item.index).ToArray();
                var omitted = take.hiddenMapSurfaces ?? System.Array.Empty<MayaTakeAsset.HiddenMapSurface>();
                surfaces = new Surface[slots.Length+omitted.Length];
                foreach (var item in omitted)
                {
                    if(item.index<0 || item.index>=surfaces.Length || surfaces[item.index].vertexCount!=0 || item.vertexCount<1)
                        throw new InvalidDataException($"Invalid removed map surface in {take.name}");
                    surfaces[item.index] = new Surface { vertexCount=item.vertexCount, excludeFromRender=true };
                }
                foreach (var slot in slots)
                {
                    var index=slot.index;
                    if (index<0 || index>=surfaces.Length || surfaces[index].vertexCount!=0)
                        throw new InvalidDataException($"Maya frame slots are out of order in {take.name}");
                    var filter = slot.GetComponent<MeshFilter>();
                    var mesh = Instantiate(filter.sharedMesh);
                    mesh.hideFlags = HideFlags.DontSave;
                    mesh.MarkDynamic();
                    filter.sharedMesh = mesh;
                    surfaces[index] = new Surface { mesh = mesh, renderer = slot.GetComponent<MeshRenderer>(), vertexCount=mesh.vertexCount,
                        vertices = new Vector3[mesh.vertexCount], normals = new Vector3[mesh.vertexCount],
                        excludeFromRender = slot.excludeFromRender };
                }
                if (surfaces.Any(item=>item.vertexCount==0))
                    throw new InvalidDataException($"Missing Maya frame slots in {take.name}");
                if(editableCast!=null)
                    FindCastTargets(visibleTake.transform);
                playing = take;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        private void LoadFbxActors(MayaTakeAsset take, bool registerCastTargets)
        {
            fbxActors = new (GameObject, AnimationClip)[take.fbxActors.Length];
            fbxPaths = new string[take.fbxActors.Length];
            firstPoses.Clear();
            for (int index = 0; index < fbxActors.Length; index++)
            {
                var source = take.fbxActors[index];
                var model = visibleTake.transform.Find(source.path);
                if (model == null || model.parent == visibleTake.transform || source.clip == null)
                    throw new InvalidDataException($"An FBX actor or clip is missing from {take.name}: {source.path}");
                fbxActors[index] = (model.gameObject, source.clip);
                fbxPaths[index] = source.path;
                var root = model.parent;
                if (!registerCastTargets || editableCast == null || castTargets.Exists(target => target.node == root))
                    continue;
                var control = source.isAdorabeezle ? editableCast.adorabeezle : editableCast.vanellope;
                castTargets.Add(new CastTarget
                {
                    node = root, actor = control, position = root.localPosition, rotation = root.localRotation,
                });
            }
        }

        public void Clear()
        {
            fileReader?.Dispose();
            sampleFile?.Dispose();
            fileReader = null;
            sampleFile = null;
            playing = null;
            lastFrame = -1;
            if (visibleTake != null)
            {
                visibleTake.SetActive(false);
                Delete(visibleTake);
            }
            if (surfaces != null)
            {
                foreach (var surface in surfaces)
                {
                    if (surface.mesh != null)
                        Delete(surface.mesh);
                }
            }
            visibleTake = null;
            surfaces = null;
            shown = null;
            sumVertices = sumNormals = null;
            sumWeights = null;
            decodedFrames.Clear();
            coveredSkin.Clear();
            scalpsTrimmed = false;
            scalpSink = null;
            cutouts.Clear();
            foreach (var mesh in trimmedMeshes)
                if (mesh != null)
                    Delete(mesh);
            trimmedMeshes.Clear();
            fbxActors = null;
            placed.Clear();
            castTargets.Clear();
        }

        private void FindCastTargets(Transform root)
        {
            var renderers=root.GetComponentsInChildren<MeshRenderer>(true);
            if(renderers.Length==0)
                return;
            var actor = renderers.All(mesh=>mesh.name.StartsWith("Vanellope",System.StringComparison.OrdinalIgnoreCase))
                ? editableCast.vanellope
                : renderers.All(mesh=>mesh.name.StartsWith("Adorabeezle",System.StringComparison.OrdinalIgnoreCase))
                    ? editableCast.adorabeezle : null;
            if(actor!=null)
            {
                castTargets.Add(new CastTarget{node=root,actor=actor,position=root.localPosition,rotation=root.localRotation});
                return;
            }
            foreach(Transform child in root)
                FindCastTargets(child);
        }

        private void RestoreActorControls()
        {
            foreach(var target in castTargets)
                target.node.SetLocalPositionAndRotation(target.position,target.rotation);
        }

        public void ApplyActorControls()
        {
            foreach(var target in castTargets)
            {
                target.position=target.node.localPosition;
                target.rotation=target.node.localRotation;
                target.actor.Apply(target.node);
            }
        }

        public void ShowGap()
        {
            if (visibleTake != null)
                Clear();
            if (!independentMap && keepFallbackInGaps && fallbackMap != null && !fallbackMap.activeSelf)
                fallbackMap.SetActive(true);
        }

        public void ResetPlacement()
        {
            RestoreActorControls();
            foreach (var state in placed.Values)
            {
                if (state.transform != null)
                    state.transform.SetLocalPositionAndRotation(state.position, state.rotation);
            }
            placed.Clear();
            foreach (var target in castTargets)
            {
                target.position = target.node.localPosition;
                target.rotation = target.node.localRotation;
            }
        }

        public void ApplyPlacement(MayaPlacement[] placements, float time)
        {
            if (visibleTake == null || placements == null)
                return;
            foreach (var track in placements)
            {
                if (!placed.TryGetValue(track.path, out var state))
                {
                    var target = string.IsNullOrEmpty(track.path) ? visibleTake.transform : visibleTake.transform.Find(track.path);
                    if (target == null)
                        continue;
                    state = (target, target.localPosition, target.localRotation);
                    placed.Add(track.path, state);
                }
                if (track.keys == null || track.keys.Length == 0)
                    continue;
                var first = track.keys[0];
                var last = first;
                for (var index = 1; index < track.keys.Length; index++)
                {
                    last = track.keys[index];
                    if (time <= last.time)
                        break;
                    first = last;
                }
                var weight = last.time > first.time ? Mathf.InverseLerp(first.time, last.time, time) : 0;
                var rotation = Quaternion.Slerp(Quaternion.Euler(first.euler), Quaternion.Euler(last.euler), weight);
                var position = Vector3.Lerp(first.position, last.position, weight);
                state.transform.SetLocalPositionAndRotation(state.position + position - rotation * track.pivot, rotation * state.rotation);
            }
        }

        private static Vector3 ReadVector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        private static void Allocate(ref byte[] buffer, int length)
        {
            if (buffer == null || buffer.Length < length)
                buffer = new byte[length];
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int length)
        {
            int offset = 0;
            while (offset < length)
            {
                int read = stream.Read(buffer, offset, length - offset);
                if (read == 0)
                    throw new EndOfStreamException("The Maya frame cache is incomplete.");
                offset += read;
            }
        }

        private static void Delete(Object obj)
        {
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }
    }
}
