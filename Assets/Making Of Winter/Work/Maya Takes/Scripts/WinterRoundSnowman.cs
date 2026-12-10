using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    /// <summary>
    /// Draws the snowman body and head of each listed take as smooth shapes with their own lumpiness, filling
    /// the same space as the low-poly Maya meshes, so the snowman can look rough early and neatly round later.
    /// The Maya meshes are only hidden while drawn here; takes not in the list keep their original shapes.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterRoundSnowman : MonoBehaviour
    {
        [Serializable]
        public struct Stage
        {
            [Tooltip("Take name, e.g. Making_Of_Winter_7.")]
            public string take;
            [Tooltip("0 is a neat round body; around .07 is clearly hand-packed and lumpy.")]
            [Range(0, .12f)] public float lumpiness;
            [Range(0, .12f)] public float headLumpiness;
            [Tooltip("Seconds into the take when the head changes (e.g. it falls and breaks). Negative: never.")]
            public float headChangeAt;
            [Range(0, .12f)] public float headLumpinessAfter;
            [Tooltip("Head scale after the change, e.g. slightly squashed where it hit the ground.")]
            public Vector3 headScaleAfter;
            [Tooltip("Hold the head at this size (Maya units, bottom kept in place) instead of the take's own, e.g. so it does not grow. Zero: use the take.")]
            public Vector3 headSize;
            [Tooltip("The head is a ball being rolled along the ground: turn it by the distance it travels, so it rolls at its real speed instead of sliding.")]
            public bool headRolls;
        }

        public PlayableDirector sequence;
        public Stage[] stages;
        public string[] bodyNames = { "DisplayBaseSnowball:snowballShape", "Snowman_Base_01Shape" };
        public string[] headNames = { "DisplayHeadSnowball:snowballShape", "Snowman_Head_02Shape" };
        [Tooltip("Face, buttons and arms; they are moved onto the round surface so they never sink into it.")]
        public string[] decorationKeywords = { "Coal", "Eye", "Smile", "Carrot", "Twig", "Head_03", "Head_04", "Head_05", "Head_06", "Head_07", "Head_08", "Head_09", "Head_10" };

        [Header("When pieces appear")]
        [Tooltip("Buttons and arms are hidden before this take starts, on every snowman.")]
        public string buttonsAndArmsFrom = "Making_Of_Winter_19";
        public string[] buttonAndArmKeywords = { "Coal_Button", "Twig" };
        [Tooltip("The face is hidden before this take starts, on every snowman.")]
        public string faceFrom = "Making_Of_Winter_20";
        public string[] faceKeywords = { "Eye", "Smile", "Carrot", "Head_03", "Head_04", "Head_05", "Head_06", "Head_07", "Head_08", "Head_09", "Head_10" };

        [Header("Snowmen outside the takes")]
        [Tooltip("Stand-in snowmen placed in the scene (e.g. behind shots whose take has none).")]
        public Transform[] extras;
        [Range(0, .12f)] public float extraLumpiness = .05f;
        [Range(0, .12f)] public float extraHeadLumpiness = .045f;
        [Tooltip("Optional material; the Maya body's own material is used when empty.")]
        public Material material;

        private const int Rings = 22, Segments = 40;
        private static readonly List<WinterRoundSnowman> active = new();
        private readonly List<Renderer> hidden = new();
        private readonly List<(Renderer body, Material material, float lumpiness, Matrix4x4 matrix)> drawn = new();
        private readonly List<Renderer> decorations = new();
        private readonly Dictionary<Transform, Vector3> decorationHomes = new();
        private readonly List<Renderer> stillHidden = new();
        private readonly Dictionary<int, Mesh> bodies = new();
        private bool hideButtonsAndArms, hideFace;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor() => Hook();
#endif

        private static void Hook()
        {
            RenderPipelineManager.beginContextRendering -= Prepare;
            RenderPipelineManager.beginContextRendering += Prepare;
            RenderPipelineManager.beginCameraRendering -= Draw;
            RenderPipelineManager.beginCameraRendering += Draw;
        }

        // Hide bodies once per frame, before any camera culls, so the Maya body never shows for a frame at a cut.
        private static void Prepare(ScriptableRenderContext context, List<Camera> cameras)
        {
            foreach (var round in active)
                round.Collect();
        }

        private static void Draw(ScriptableRenderContext context, Camera camera)
        {
            foreach (var round in active)
                round.DrawFor(camera);
        }

        private void OnEnable() => active.Add(this);

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void KeepSavedScenesClean()
        {
            // Stand-in snowmen live in the scene, so their pieces go back home before it is written.
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += (_, _) =>
            {
                foreach (var round in active)
                    round.SendDecorationsHome();
            };
        }
#endif

        private void LateUpdate() => Collect();

        private void OnDisable()
        {
            active.Remove(this);
            Restore();
            foreach (var body in bodies.Values)
            {
                if (Application.isPlaying)
                    Destroy(body);
                else
                    DestroyImmediate(body);
            }
            bodies.Clear();
        }

        private void SendDecorationsHome()
        {
            foreach (var home in decorationHomes)
                if (home.Key != null)
                    home.Key.localPosition = home.Value;
            decorationHomes.Clear();
        }

        private void Restore()
        {
            SendDecorationsHome();
            foreach (var body in hidden)
                if (body != null)
                    body.forceRenderingOff = false;
            hidden.Clear();
            drawn.Clear();
        }

        private void Collect()
        {
            SendDecorationsHome();
            drawn.Clear();
            decorations.Clear();
            stillHidden.Clear();
            hideButtonsAndArms = Before(buttonsAndArmsFrom);
            hideFace = Before(faceFrom);
            if (extras != null)
                foreach (var extra in extras)
                    if (extra != null && extra.gameObject.activeInHierarchy)
                        CollectFrom(extra, new Stage { lumpiness = extraLumpiness, headLumpiness = extraHeadLumpiness, headChangeAt = -1 }, false);
            if (stages != null)
                foreach (var player in FindObjectsByType<MayaTakePlayer>(FindObjectsInactive.Exclude))
                {
                    var take = player.VisibleTake;
                    int stage = take == null ? -1 : Array.FindIndex(stages, s => s.take == take.name);
                    if (stage < 0)
                        continue;
                    var entry = stages[stage];
                    CollectFrom(take.transform, entry, entry.headChangeAt >= 0 && TimeInto(take.name) >= entry.headChangeAt);
                }
            foreach (var body in hidden)
                if (body != null && !stillHidden.Contains(body))
                    body.forceRenderingOff = false;
            hidden.Clear();
            hidden.AddRange(stillHidden);
            SeatDecorations();
        }

        private void CollectFrom(Transform root, Stage entry, bool changed)
        {
            foreach (var body in root.GetComponentsInChildren<Renderer>(true))
            {
                if (body.enabled && body.gameObject.activeInHierarchy && IsDecoration(body.name))
                    decorations.Add(body);
                if (hideFace && Matches(body.name, faceKeywords) || hideButtonsAndArms && Matches(body.name, buttonAndArmKeywords))
                {
                    if (!body.forceRenderingOff)
                        body.forceRenderingOff = true;
                    stillHidden.Add(body);
                    continue;
                }
                bool isBody = Array.IndexOf(bodyNames, body.name) >= 0, isHead = Array.IndexOf(headNames, body.name) >= 0;
                if (!isBody && !isHead)
                    continue;
                float lumpiness = isBody ? entry.lumpiness : changed ? entry.headLumpinessAfter : entry.headLumpiness;
                var scale = isHead && changed && entry.headScaleAfter != Vector3.zero ? entry.headScaleAfter : Vector3.one;
                if (isHead && entry.headSize != Vector3.zero)
                {
                    var own = body.localBounds.size;
                    scale = Vector3.Scale(scale, new Vector3(Ratio(entry.headSize.x, own.x), Ratio(entry.headSize.y, own.y), Ratio(entry.headSize.z, own.z)));
                }
                // Only touch the flag when it changes; toggling it every frame makes the
                // GPU Resident Drawer flash the original body.
                if (!body.forceRenderingOff)
                    body.forceRenderingOff = true;
                stillHidden.Add(body);
                if (body.enabled && body.gameObject.activeInHierarchy)
                    drawn.Add((body, material != null ? material : body.sharedMaterial, lumpiness,
                        isHead && entry.headRolls ? RollingMatrix(body) : ShapeMatrix(body, scale)));
            }
        }

        private bool IsDecoration(string name)
        {
            // Only the snowman's own pieces, so a character standing beside it never shrinks it.
            if (!name.StartsWith("Snowman_"))
                return false;
            foreach (var keyword in decorationKeywords)
                if (name.Contains(keyword))
                    return true;
            return false;
        }

        private static float Ratio(float size, float own) => own > 1e-4f ? size / own : 1;

        private static bool Matches(string name, string[] keywords)
        {
            if (keywords == null || !name.StartsWith("Snowman_"))
                return false;
            foreach (var keyword in keywords)
                if (name.Contains(keyword))
                    return true;
            return false;
        }

        // True while the timeline is before the named take starts.
        private bool Before(string take)
        {
            if (string.IsNullOrEmpty(take) || sequence == null || sequence.playableAsset is not TimelineAsset timeline)
                return false;
            foreach (var track in timeline.GetOutputTracks())
                if (track is MayaTakeTrack)
                    foreach (var clip in track.GetClips())
                        if (clip.displayName == take)
                            return sequence.time < clip.start;
            return false;
        }

        // A rolled ball: the take keeps its transform where the roll started and moves only the vertices,
        // so the bounds' offset from the transform is the distance rolled. Turning by distance / radius makes the
        // surface stay put where it touches the snow. The size is the width across the roll, which does not wobble.
        private static Matrix4x4 RollingMatrix(Renderer body)
        {
            var local = body.localBounds;
            var toWorld = body.localToWorldMatrix;
            var center = toWorld.MultiplyPoint3x4(local.center);
            var travel = toWorld.MultiplyVector(local.center);
            travel.y = 0;
            var axis = travel.sqrMagnitude > 1e-8f ? Vector3.Cross(Vector3.up, travel.normalized) : body.transform.forward;
            var localAxis = body.transform.InverseTransformDirection(axis).normalized;
            float across = Mathf.Abs(localAxis.x) * local.size.x + Mathf.Abs(localAxis.y) * local.size.y + Mathf.Abs(localAxis.z) * local.size.z;
            float diameter = toWorld.MultiplyVector(localAxis).magnitude * across;
            float angle = diameter > 1e-4f ? travel.magnitude / (diameter * .5f) * Mathf.Rad2Deg : 0;
            return Matrix4x4.TRS(center, Quaternion.AngleAxis(angle, axis) * body.transform.rotation, Vector3.one * diameter);
        }

        private static Matrix4x4 ShapeMatrix(Renderer body, Vector3 scale)
        {
            // Follow the mesh's own space, so a rolling or tumbling ball keeps its size and turns with it.
            var local = body.localBounds;
            var size = Vector3.Scale(local.size, scale);
            // A squashed head stays resting on the ground instead of sinking into it.
            var center = local.center + Vector3.down * (local.size.y - size.y) * .5f;
            return body.localToWorldMatrix * Matrix4x4.TRS(center, Quaternion.identity, size);
        }

        // Each piece keeps the depth it had in the low-poly surface, measured again on the round one.
        private void SeatDecorations()
        {
            var pushes = new Dictionary<Renderer, Vector3>();
            foreach (var piece in decorations)
            {
                int owner = -1;
                float best = float.MaxValue;
                var point = piece.bounds.center;
                for (int i = 0; i < drawn.Count; i++)
                {
                    float reach = drawn[i].matrix.inverse.MultiplyPoint3x4(point).magnitude / .5f;
                    if (reach > .5f && reach < 1.4f && Mathf.Abs(reach - 1) < best)
                    {
                        best = Mathf.Abs(reach - 1);
                        owner = i;
                    }
                }
                if (owner >= 0)
                    pushes[piece] = Push(drawn[owner], point);
            }
            foreach (var push in pushes)
            {
                var piece = push.Key;
                var offset = push.Value;
                // Fingers move with their arm so the twig stays in one piece.
                if (piece.name.Contains("Finger"))
                {
                    float nearest = float.MaxValue;
                    foreach (var other in pushes)
                        if (other.Key.name.Contains("Arm"))
                        {
                            float distance = (other.Key.bounds.center - piece.bounds.center).sqrMagnitude;
                            if (distance < nearest)
                            {
                                nearest = distance;
                                offset = other.Value;
                            }
                        }
                }
                if (offset.sqrMagnitude < 1e-8f)
                    continue;
                var mover = piece.transform;
                if (!decorationHomes.ContainsKey(mover))
                    decorationHomes[mover] = mover.localPosition;
                mover.position += offset;
            }
        }

        private static Vector3 Push((Renderer body, Material material, float lumpiness, Matrix4x4 matrix) shape, Vector3 point)
        {
            var unit = shape.matrix.inverse.MultiplyPoint3x4(point).normalized;
            float lat = Mathf.Acos(Mathf.Clamp(unit.y, -1, 1)), lon = Mathf.Atan2(unit.z, unit.x);
            float lump = Mathf.Sin(lon * 3 + 1.3f) * Mathf.Sin(lat * 2.1f + .4f) + .6f * Mathf.Sin(lon * 5 - lat * 3 + .7f);
            float radius = .5f * (1 + shape.lumpiness * lump) / (1 + 1.6f * shape.lumpiness);
            var center = shape.matrix.MultiplyPoint3x4(Vector3.zero);
            var round = shape.matrix.MultiplyPoint3x4(unit * radius) - center;
            float low = SurfaceDistance(shape.body, center, round.normalized);
            if (low <= 0)
                return Vector3.zero;
            return round.normalized * Mathf.Clamp(round.magnitude - low, -.3f, .6f);
        }

        // Distance from the centre to the low-poly surface along a direction (the farthest hit).
        private static float SurfaceDistance(Renderer body, Vector3 origin, Vector3 direction)
        {
            var filter = body.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return -1;
            var mesh = filter.sharedMesh;
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var toWorld = body.transform.localToWorldMatrix;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = toWorld.MultiplyPoint3x4(vertices[i]);
            float far = -1;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                Vector3 a = vertices[triangles[t]], b = vertices[triangles[t + 1]], c = vertices[triangles[t + 2]];
                Vector3 ab = b - a, ac = c - a, p = Vector3.Cross(direction, ac);
                float det = Vector3.Dot(ab, p);
                if (Mathf.Abs(det) < 1e-8f)
                    continue;
                var o = origin - a;
                float u = Vector3.Dot(o, p) / det;
                if (u < 0 || u > 1)
                    continue;
                var q = Vector3.Cross(o, ab);
                float v = Vector3.Dot(direction, q) / det;
                if (v < 0 || u + v > 1)
                    continue;
                far = Mathf.Max(far, Vector3.Dot(ac, q) / det);
            }
            return far;
        }

        private void DrawFor(Camera camera)
        {
            foreach (var (body, bodyMaterial, lumpiness, matrix) in drawn)
            {
                if (body == null)
                    continue;
                Graphics.DrawMesh(Body(lumpiness), matrix, bodyMaterial, body.gameObject.layer, camera, 0, null,
                    ShadowCastingMode.On, true);
            }
        }

        private float TimeInto(string take)
        {
            if (sequence == null || sequence.playableAsset is not TimelineAsset timeline)
                return 0;
            double now = sequence.time;
            foreach (var track in timeline.GetOutputTracks())
                if (track is MayaTakeTrack)
                    foreach (var clip in track.GetClips())
                        if (clip.displayName == take && now >= clip.start && now < clip.end)
                            return (float)((now - clip.start) * clip.timeScale);
            return 0;
        }

        private Mesh Body(float lumpiness)
        {
            int key = Mathf.RoundToInt(lumpiness * 1000);
            if (bodies.TryGetValue(key, out var cached) && cached != null)
                return cached;
            // Coarser rings while lumpy give a hand-packed silhouette; a neat body gets a fine, even surface.
            float rough = Mathf.Clamp01(lumpiness / .07f);
            int rings = Mathf.RoundToInt(Mathf.Lerp(Rings, 12, rough)), segments = Mathf.RoundToInt(Mathf.Lerp(Segments, 20, rough));
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i <= rings; i++)
            {
                float lat = Mathf.PI * i / rings;
                for (int j = 0; j <= segments; j++)
                {
                    float lon = 2 * Mathf.PI * j / segments;
                    var normal = new Vector3(Mathf.Sin(lat) * Mathf.Cos(lon), Mathf.Cos(lat), Mathf.Sin(lat) * Mathf.Sin(lon));
                    float noise = Mathf.Sin(i * 12.9898f + j % segments * 78.233f) * 43758.5453f;
                    noise -= Mathf.Floor(noise);
                    float lump = Mathf.Sin(lon * 3 + 1.3f) * Mathf.Sin(lat * 2.1f + .4f) + .6f * Mathf.Sin(lon * 5 - lat * 3 + .7f)
                        + .5f * (noise - .5f) * Mathf.Sin(lat);
                    // Unit diameter, so the matrix scale is the Maya body's bounds.
                    vertices.Add(normal * .5f * (1 + lumpiness * lump) / (1 + 1.6f * lumpiness));
                }
            }
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < segments; j++)
                {
                    int a = i * (segments + 1) + j, b = a + segments + 1;
                    triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                    triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
                }
            var mesh = new Mesh { name = "Snowman body " + key, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            var normals = mesh.normals;
            for (int i = 0; i <= rings; i++)
            {
                int a = i * (segments + 1), b = a + segments;
                normals[a] = normals[b] = (normals[a] + normals[b]).normalized;
            }
            mesh.normals = normals;
            mesh.RecalculateBounds();
            bodies[key] = mesh;
            return mesh;
        }
    }
}
