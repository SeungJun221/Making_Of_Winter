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
                foreach (var actor in fbxActors)
                    actor.clip.SampleAnimation(actor.model, Mathf.Min(seconds, actor.clip.length));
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
            for (int index = 0; index < surfaces.Length; index++)
            {
                var surface = surfaces[index];
                if (surface.renderer != null)
                    surface.renderer.enabled = shown[index] && !surface.excludeFromRender;
                if (!shown[index] || surface.excludeFromRender)
                    continue;
                surface.mesh.SetVertices(surface.vertices);
                surface.mesh.SetNormals(surface.normals);
                surface.mesh.RecalculateBounds();
            }
            if (!scalpsTrimmed)
            {
                scalpsTrimmed = true;
                TrimBareScalps();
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
                int current = Mathf.Max(lastFrame, 0);
                SampleFbx(0);
                var trimmed = TrimCovered(skin, clothes, covering.reach);
                SampleFbx(current);
                if (trimmed == null)
                    continue;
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

        private static Mesh TrimCovered(SkinnedMeshRenderer skin, SkinnedMeshRenderer[] clothes, float reach)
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
                if (coveredCount == 0)
                    return null;
                var trimmed = Object.Instantiate(skin.sharedMesh);
                trimmed.name = skin.sharedMesh.name + " (covered skin hidden)";
                trimmed.hideFlags = HideFlags.DontSave;
                DropTriangles(trimmed, covered);
                return trimmed;
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        /// <summary>Marks the points whose ray out along its direction meets one of the triangles within reach.</summary>
        private static bool[] Covered(Vector3[] points, Vector3[] directions, List<Vector3> corners, float reach, out int count)
        {
            // Bucket the triangles by the cells their corners fall in, so each ray only tests nearby ones.
            float cell = Mathf.Max(reach, 1e-3f);
            var grid = new Dictionary<Vector3Int, List<int>>();
            for (int t = 0; t < corners.Count; t += 3)
            {
                var seen = new HashSet<Vector3Int>();
                for (int k = 0; k < 3; k++)
                {
                    var key = Cell(corners[t + k], cell);
                    if (!seen.Add(key))
                        continue;
                    if (!grid.TryGetValue(key, out var list))
                        grid[key] = list = new List<int>();
                    list.Add(t);
                }
            }
            var covered = new bool[points.Length];
            count = 0;
            for (int v = 0; v < points.Length; v++)
            {
                var direction = directions[v];
                // Start a little inside, so a cover lying right on the surface still counts.
                var origin = points[v] - direction * (reach * .1f);
                var near = Cell(origin + direction * (reach * .5f), cell);
                for (int x = -1; x <= 1 && !covered[v]; x++)
                for (int y = -1; y <= 1 && !covered[v]; y++)
                for (int z = -1; z <= 1 && !covered[v]; z++)
                {
                    if (!grid.TryGetValue(near + new Vector3Int(x, y, z), out var list))
                        continue;
                    foreach (int t in list)
                        if (Hits(origin, direction, reach * 1.1f, corners[t], corners[t + 1], corners[t + 2]))
                        {
                            covered[v] = true;
                            count++;
                            break;
                        }
                }
            }
            return covered;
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
                string character = scalp.renderer.name.Split(':')[0];
                var corners = new List<Vector3>();
                for (int other = 0; other < surfaces.Length; other++)
                {
                    var hair = surfaces[other];
                    if (hair.renderer == null || hair.vertices == null || !shown[other] ||
                        !hair.renderer.name.StartsWith(character + ":", System.StringComparison.Ordinal) ||
                        hair.renderer.name.IndexOf("hair", System.StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var toWorld = hair.renderer.transform.localToWorldMatrix;
                    var triangles = hair.mesh.triangles;
                    for (int i = 0; i < triangles.Length; i++)
                        corners.Add(toWorld.MultiplyPoint3x4(hair.vertices[triangles[i]]));
                }
                if (corners.Count == 0)
                    continue;
                var scalpToWorld = scalp.renderer.transform.localToWorldMatrix;
                var points = new Vector3[scalp.vertices.Length];
                var directions = new Vector3[scalp.vertices.Length];
                for (int v = 0; v < points.Length; v++)
                {
                    points[v] = scalpToWorld.MultiplyPoint3x4(scalp.vertices[v]);
                    directions[v] = scalpToWorld.MultiplyVector(scalp.normals[v]).normalized;
                }
                float reach = scalp.mesh.bounds.size.magnitude * scalpToWorld.lossyScale.x * .35f;
                var underHair = Covered(points, directions, corners, reach, out _);
                for (int v = 0; v < underHair.Length; v++)
                    underHair[v] = !underHair[v];
                // Any corner out from under the hair is enough: those edge triangles stick out past the strands as dark shards.
                DropTriangles(scalp.mesh, underHair, 1);
            }
        }

        private static Vector3Int Cell(Vector3 point, float size) =>
            new(Mathf.FloorToInt(point.x / size), Mathf.FloorToInt(point.y / size), Mathf.FloorToInt(point.z / size));

        // Möller–Trumbore, either side of the triangle.
        private static bool Hits(Vector3 origin, Vector3 direction, float length, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a;
            var ac = c - a;
            var p = Vector3.Cross(direction, ac);
            float det = Vector3.Dot(ab, p);
            if (det > -1e-8f && det < 1e-8f)
                return false;
            float inverse = 1 / det;
            var s = origin - a;
            float u = Vector3.Dot(s, p) * inverse;
            if (u < 0 || u > 1)
                return false;
            var q = Vector3.Cross(s, ab);
            float w = Vector3.Dot(direction, q) * inverse;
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

        private void Open(MayaTakeAsset take)
        {
            Clear();
            try
            {
                visibleTake = Instantiate(take.layout, transform, false);
                visibleTake.name = take.name;
                visibleTake.hideFlags = HideFlags.DontSave;
                if (fallbackMap != null && !independentMap)
                    fallbackMap.SetActive(!take.containsMap);
                if (take.fbxActors != null && take.fbxActors.Length > 0)
                {
                    LoadFbxActors(take);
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

        private void LoadFbxActors(MayaTakeAsset take)
        {
            fbxActors = new (GameObject, AnimationClip)[take.fbxActors.Length];
            for (int index = 0; index < fbxActors.Length; index++)
            {
                var source = take.fbxActors[index];
                var model = visibleTake.transform.Find(source.path);
                if (model == null || model.parent == visibleTake.transform || source.clip == null)
                    throw new InvalidDataException($"An FBX actor or clip is missing from {take.name}: {source.path}");
                fbxActors[index] = (model.gameObject, source.clip);
                if (editableCast == null)
                    continue;
                var control = source.isAdorabeezle ? editableCast.adorabeezle : editableCast.vanellope;
                var root = model.parent;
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
