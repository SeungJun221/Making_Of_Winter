using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    /// <summary>
    /// A band of packed, worn snow left behind a rolling snowball. It lies in the ground dent and grows
    /// behind the ball as Timeline time passes the moment the ball rolled over each point.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class WinterRollTrack : MonoBehaviour
    {
        public PlayableDirector sequence;
        [Tooltip("When the ball's centre passed each point, in timeline seconds.")]
        public float[] times;
        [Tooltip("Track centre line on the undisturbed snow surface, local to this object.")]
        public Vector3[] points;
        [Tooltip("Timeline seconds at which the whole track appears at once, e.g. the start of its cut. Negative grows it behind the ball instead.")]
        public float appearWholeAt = -1;
        [Min(.1f)] public float width = 1.5f;
        [Tooltip("Depth of the matching ground dent, so the band lies inside it.")]
        [Min(0)] public float dentDepth = .12f;
        [Tooltip("Height above the dent, so the band never sinks into the snow surface.")]
        [Min(0)] public float lift = .06f;

        private const int Across = 7;
        private static readonly List<WinterRollTrack> active = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector3> normals = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<int> triangles = new();
        private Mesh mesh;
        private float builtFor = float.NaN;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor() => Hook();
#endif

        private static void Hook()
        {
            RenderPipelineManager.beginContextRendering -= Build;
            RenderPipelineManager.beginContextRendering += Build;
        }

        private static void Build(ScriptableRenderContext context, List<Camera> cameras)
        {
            foreach (var track in active)
                track.Rebuild();
        }

        private void OnEnable()
        {
            active.Add(this);
            mesh = new Mesh { name = "Rolled snow track", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            builtFor = float.NaN;
        }

        private void OnDisable()
        {
            active.Remove(this);
            if (mesh != null)
            {
                if (Application.isPlaying)
                    Destroy(mesh);
                else
                    DestroyImmediate(mesh);
            }
            mesh = null;
        }

        private void Rebuild()
        {
            if (mesh == null || sequence == null || times == null || points == null || times.Length < 2)
                return;
            float now = (float)sequence.time;
            if (appearWholeAt >= 0)
                now = now >= appearWholeAt - 1e-4f ? float.PositiveInfinity : float.NegativeInfinity;
            if (now == builtFor)
                return;
            builtFor = now;
            vertices.Clear(); normals.Clear(); uvs.Clear(); triangles.Clear();

            int count = 0;
            float along = 0;
            for (int i = 0; i < times.Length && times[i] <= now; i++)
            {
                AddSection(points[i], i, ref along, ref count);
                // Stop the band at the ball's current position between samples.
                if (i + 1 < times.Length && times[i + 1] > now && now > times[i])
                    AddSection(Vector3.Lerp(points[i], points[i + 1], Mathf.InverseLerp(times[i], times[i + 1], now)), i, ref along, ref count);
            }
            mesh.Clear();
            if (count < 2)
                return;
            for (int s = 0; s < count - 1; s++)
                for (int a = 0; a < Across - 1; a++)
                {
                    int v = s * Across + a;
                    triangles.Add(v); triangles.Add(v + Across); triangles.Add(v + 1);
                    triangles.Add(v + 1); triangles.Add(v + Across); triangles.Add(v + Across + 1);
                }
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
        }

        private void AddSection(Vector3 center, int index, ref float along, ref int count)
        {
            int next = Mathf.Min(index + 1, points.Length - 1), previous = Mathf.Max(index - 1, 0);
            var forward = points[next] - points[previous];
            forward.y = 0;
            var side = Vector3.Cross(Vector3.up, forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward);
            if (count > 0)
                along += Vector3.Distance(center, vertices[(count - 1) * Across + Across / 2] + Vector3.up * dentDepth);
            for (int a = 0; a < Across; a++)
            {
                float v = a / (float)(Across - 1);
                float offset = (v - .5f) * width;
                // Follow the dent's hollow profile, lifted a little so the band never sinks into the snow.
                float edge = Mathf.Abs(offset) / (width * .5f);
                float hollow = Mathf.Max(0, 1 - edge * edge);
                vertices.Add(center + side * offset + Vector3.up * (lift - dentDepth * hollow * hollow));
                normals.Add(Vector3.up);
                uvs.Add(new Vector2(along / width, v));
            }
            count++;
        }
    }
}
