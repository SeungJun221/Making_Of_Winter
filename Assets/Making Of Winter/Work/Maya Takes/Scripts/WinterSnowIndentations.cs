using System;
using UnityEngine;

namespace MakingOfWinter
{
    [ExecuteAlways, RequireComponent(typeof(MeshFilter))]
    public sealed class WinterSnowIndentations : MonoBehaviour
    {
        [Serializable]
        public struct Indentation
        {
            public float start;
            [Tooltip("Seconds the dent takes to form. 0 makes it appear whole at Start, e.g. on a cut.")]
            [Min(0)] public float growthTime;
            public Vector2 center;
            public Vector2 radii;
            [Min(0)] public float depth;
            [Min(0)] public float bank;
        }

        public Mesh baseMesh;
        public Indentation[] indentations;

        private MeshFilter surface;
        private Mesh shaped;
        private Vector3[] flat;
        private Vector3[] snow;
        private float[] growth;
        // For each indentation, the only vertices it can reach, so many small marks stay cheap.
        private int[][] reach;

        private void OnValidate()
        {
            reach = null;
            growth = null;
        }

        private void FindReach()
        {
            reach = new int[indentations.Length][];
            var near = new System.Collections.Generic.List<int>();
            for (int index = 0; index < indentations.Length; index++)
            {
                var entry = indentations[index];
                // Outside sqrt(1.8) radii the shape adds nothing, at any growth.
                float rx = Mathf.Max(.01f, entry.radii.x) * 1.35f, rz = Mathf.Max(.01f, entry.radii.y) * 1.35f;
                near.Clear();
                for (int vertex = 0; vertex < flat.Length; vertex++)
                {
                    var point = flat[vertex];
                    if (Mathf.Abs(point.x - entry.center.x) <= rx && Mathf.Abs(point.z - entry.center.y) <= rz)
                        near.Add(vertex);
                }
                reach[index] = near.ToArray();
            }
        }

        private void OnEnable()
        {
            surface = GetComponent<MeshFilter>();
            if (baseMesh != null)
                surface.sharedMesh = baseMesh;
        }

        public void Sample(float seconds)
        {
            if (!isActiveAndEnabled || baseMesh == null || indentations == null || indentations.Length == 0)
                return;
            if (surface == null)
                surface = GetComponent<MeshFilter>();
            if (growth == null || growth.Length != indentations.Length)
                growth = new float[indentations.Length];
            bool changed = false;
            bool hasDepressions = false;
            for (int index = 0; index < indentations.Length; index++)
            {
                var entry = indentations[index];
                float next = entry.growthTime <= 0
                    ? (seconds >= entry.start - 1e-4f ? 1 : 0)
                    : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(entry.start, entry.start + entry.growthTime, seconds));
                changed |= !Mathf.Approximately(next, growth[index]);
                hasDepressions |= next >= .001f;
                growth[index] = next;
            }
            if (!hasDepressions)
            {
                if (surface.sharedMesh != baseMesh)
                    surface.sharedMesh = baseMesh;
                return;
            }
            if (!changed && shaped != null)
            {
                if (surface.sharedMesh != shaped)
                    surface.sharedMesh = shaped;
                return;
            }

            if (shaped == null)
            {
                shaped = Instantiate(baseMesh);
                shaped.name = "Snow with growing indentations";
                shaped.hideFlags = HideFlags.DontSave;
                shaped.MarkDynamic();
                flat = baseMesh.vertices;
                snow = new Vector3[flat.Length];
            }
            if (surface.sharedMesh != shaped)
                surface.sharedMesh = shaped;

            if (reach == null || reach.Length != indentations.Length)
                FindReach();
            Array.Copy(flat, snow, flat.Length);
            for (int index = 0; index < indentations.Length; index++)
            {
                float amount = growth[index];
                if (amount < .001f)
                    continue;
                var entry = indentations[index];
                float width = Mathf.Lerp(.34f, 1, Mathf.Sqrt(amount));
                foreach (int vertex in reach[index])
                {
                    var point = flat[vertex];
                    float u = (point.x - entry.center.x) / Mathf.Max(.01f, entry.radii.x * width);
                    float v = (point.z - entry.center.y) / Mathf.Max(.01f, entry.radii.y * width);
                    float square = u * u + v * v;
                    if (square > 1.8f)
                        continue;
                    float edge = Mathf.Sqrt(square) + .07f * Mathf.Sin(point.x * 2.7f - point.z * 1.9f);
                    float hollow = Mathf.Max(0, 1 - edge * edge);
                    float lip = Mathf.Max(0, 1 - Mathf.Abs(edge - .94f) / .37f);
                    snow[vertex].y += amount * (entry.bank * lip * lip - entry.depth * hollow * hollow);
                }
            }
            shaped.vertices = snow;
            shaped.RecalculateBounds();
            shaped.RecalculateNormals();
            shaped.RecalculateTangents();
        }

        private void OnDisable()
        {
            if (shaped == null)
                return;
            if (surface != null && surface.sharedMesh == shaped)
                surface.sharedMesh = baseMesh;
            if (Application.isPlaying)
                Destroy(shaped);
            else
                DestroyImmediate(shaped);
            shaped = null;
            growth = null;
            reach = null;
        }

#if UNITY_EDITOR
        private bool restorePreviewAfterSave;

        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterSceneSave()
        {
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += (scene, _) =>
            {
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var floor in root.GetComponentsInChildren<WinterSnowIndentations>(true))
                    {
                        var filter = floor.GetComponent<MeshFilter>();
                        floor.restorePreviewAfterSave = floor.shaped != null && filter.sharedMesh == floor.shaped;
                        if (floor.baseMesh != null && (floor.restorePreviewAfterSave || filter.sharedMesh == null))
                            filter.sharedMesh = floor.baseMesh;
                    }
            };
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += scene =>
            {
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var floor in root.GetComponentsInChildren<WinterSnowIndentations>(true))
                    {
                        if (floor.restorePreviewAfterSave && floor.isActiveAndEnabled && floor.shaped != null)
                            floor.GetComponent<MeshFilter>().sharedMesh = floor.shaped;
                        floor.restorePreviewAfterSave = false;
                    }
            };
        }
#endif
    }
}
