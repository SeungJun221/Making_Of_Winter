using UnityEngine;
using UnityEngine.Playables;

namespace MakingOfWinter
{
    /// <summary>
    /// Marks where a held snowball starts. Move this object in the Scene view: the ball keeps the same
    /// offset from the hand while it is held, then flies from the hand into its original arc and lands on
    /// time. Moving it rewrites the ball's position keys and its motion blur flight.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterHeldSnowball : MonoBehaviour
    {
        public PlayableDirector sequence;
        [Tooltip("Animation clip that moves the ball.")]
        public AnimationClip clip;
        [Tooltip("Path of the ball in that clip.")]
        public string ballPath = "15 Vanellope thrown ball";
        public Transform ball;
        [Tooltip("Motion blur drawing the ball in flight; re-baked from the new keys.")]
        public WinterSnowballBlur blur;

        [Header("Timing (timeline seconds)")]
        public float holdStart = 32.2917f;
        public float release = 32.7917f;
        public float impact = 33.7083f;

        [Header("Baked from the take (ball parent space)")]
        [Tooltip("Hand centre at each frame while held.")]
        public float[] handTimes;
        public Vector3[] handPositions;
        [Tooltip("Original flight the ball joins after leaving the hand.")]
        public float[] arcTimes;
        public Vector3[] arcPositions;

        [SerializeField, HideInInspector] private Vector3 bakedFor = new(float.NaN, 0, 0);

#if UNITY_EDITOR
        private double lastChange = -1;

        private void Update()
        {
            if (Application.isPlaying)
                return;
            if (transform.localPosition != bakedFor)
            {
                Bake();
                lastChange = UnityEditor.EditorApplication.timeSinceStartup;
            }
            else if (lastChange >= 0 && UnityEditor.EditorApplication.timeSinceStartup - lastChange > .5)
            {
                lastChange = -1;
                if (clip != null)
                    UnityEditor.AssetDatabase.SaveAssetIfDirty(clip);
            }
        }

        [ContextMenu("Bake Now")]
        public void Bake()
        {
            if (clip == null || handTimes == null || handTimes.Length == 0 || arcTimes == null || arcTimes.Length < 2)
                return;
            bakedFor = transform.localPosition;
            var offset = transform.localPosition - Lerp(handTimes, handPositions, holdStart);
            var fromHand = Lerp(handTimes, handPositions, release) + offset;
            var arcOffset = fromHand - Lerp(arcTimes, arcPositions, release);

            string[] props = { "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z" };
            var curves = new AnimationCurve[3];
            var bindings = new UnityEditor.EditorCurveBinding[3];
            for (int a = 0; a < 3; a++)
            {
                bindings[a] = UnityEditor.EditorCurveBinding.FloatCurve(ballPath, typeof(Transform), props[a]);
                var old = UnityEditor.AnimationUtility.GetEditorCurve(clip, bindings[a]) ?? new AnimationCurve();
                curves[a] = new AnimationCurve();
                foreach (var key in old.keys)
                    if (key.time < holdStart - 1e-3f || key.time > impact + 1e-3f)
                        curves[a].AddKey(key);
            }
            void Key(float time, Vector3 p)
            {
                for (int a = 0; a < 3; a++)
                    curves[a].AddKey(new Keyframe(time, p[a]));
            }
            for (int i = 0; i < handTimes.Length; i++)
                if (handTimes[i] >= holdStart - 1e-4f && handTimes[i] <= release + 1e-4f)
                    Key(handTimes[i], handPositions[i] + offset);
            for (int f = 1; ; f++)
            {
                float t = Mathf.Min(impact, release + f / 48f);
                float u = (t - release) / (impact - release);
                // Leaves the hand fast and settles into the original arc well before the hit.
                float join = 1 - (1 - u) * (1 - u);
                Key(t, Lerp(arcTimes, arcPositions, t) + arcOffset * (1 - join));
                if (t >= impact)
                    break;
            }
            UnityEditor.Undo.RecordObject(clip, "Move held snowball");
            for (int a = 0; a < 3; a++)
            {
                for (int i = 0; i < curves[a].length; i++)
                {
                    UnityEditor.AnimationUtility.SetKeyLeftTangentMode(curves[a], i, UnityEditor.AnimationUtility.TangentMode.Linear);
                    UnityEditor.AnimationUtility.SetKeyRightTangentMode(curves[a], i, UnityEditor.AnimationUtility.TangentMode.Linear);
                }
                UnityEditor.AnimationUtility.SetEditorCurve(clip, bindings[a], curves[a]);
            }
            UnityEditor.EditorUtility.SetDirty(clip);
            BakeBlur(curves);
            if (sequence != null)
                sequence.Evaluate();
        }

        private void BakeBlur(AnimationCurve[] position)
        {
            if (blur == null)
                return;
            var scale = new AnimationCurve[3];
            string[] props = { "m_LocalScale.x", "m_LocalScale.y", "m_LocalScale.z" };
            for (int a = 0; a < 3; a++)
                scale[a] = UnityEditor.AnimationUtility.GetEditorCurve(clip,
                    UnityEditor.EditorCurveBinding.FloatCurve(ballPath, typeof(Transform), props[a]));
            var times = new System.Collections.Generic.List<float>();
            float end = impact - .002f;
            for (float t = release; t < end; t += 1 / 120f)
                times.Add(t);
            times.Add(end);
            UnityEditor.Undo.RecordObject(blur, "Move held snowball");
            blur.times = times.ToArray();
            blur.positions = new Vector3[times.Count];
            blur.rotations = new Quaternion[times.Count];
            blur.scales = new Vector3[times.Count];
            var rotation = ball != null ? ball.localRotation : Quaternion.identity;
            for (int i = 0; i < times.Count; i++)
            {
                float t = times[i];
                blur.positions[i] = new Vector3(position[0].Evaluate(t), position[1].Evaluate(t), position[2].Evaluate(t));
                blur.rotations[i] = rotation;
                blur.scales[i] = scale[0] != null
                    ? new Vector3(scale[0].Evaluate(t), scale[1].Evaluate(t), scale[2].Evaluate(t))
                    : Vector3.one;
            }
            blur.flightStarts = new[] { 0 };
            UnityEditor.EditorUtility.SetDirty(blur);
        }
#endif

        private static Vector3 Lerp(float[] times, Vector3[] values, float time)
        {
            if (time <= times[0])
                return values[0];
            for (int i = 0; i + 1 < times.Length; i++)
                if (time <= times[i + 1])
                    return Vector3.Lerp(values[i], values[i + 1], Mathf.InverseLerp(times[i], times[i + 1], time));
            return values[values.Length - 1];
        }

        private void OnDrawGizmos()
        {
            float radius = ball != null ? ball.lossyScale.x * .5f : .3f;
            Gizmos.color = new Color(.4f, .8f, 1f, .9f);
            Gizmos.DrawWireSphere(transform.position, Mathf.Max(radius, .3f));
        }
    }
}
