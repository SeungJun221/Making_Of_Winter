using System;
using UnityEngine;

namespace MakingOfWinter
{
    [ExecuteAlways]
    public sealed class WinterEditableCast : MonoBehaviour
    {
        [Serializable]
        public sealed class Actor
        {
            public Transform root;
            public GameObject model;
            public GameObject scenePose;
            [HideInInspector] public Vector3 originalPosition;
            [HideInInspector] public Quaternion originalRotation = Quaternion.identity;

            public void Apply(Transform target)
            {
                if (root == null)
                    return;
                var change = root.rotation*Quaternion.Inverse(originalRotation);
                var offset = root.position-originalPosition;
                if (offset.sqrMagnitude<1e-10f && Quaternion.Angle(change,Quaternion.identity)<.001f)
                    return;
                var position = originalPosition+offset+change*(target.position-originalPosition);
                target.SetPositionAndRotation(position,change*target.rotation);
            }

            public void ShowModel(bool visible, bool useFbx)
            {
                bool showFbx = useFbx || scenePose == null;
                SetRendering(model, visible && showFbx);
                SetRendering(scenePose, visible && !showFbx);
            }

            private static void SetRendering(GameObject target, bool visible)
            {
                if (target == null)
                    return;
                foreach (var renderer in target.GetComponentsInChildren<Renderer>(true))
                    renderer.forceRenderingOff = !visible;
            }
        }

        public Actor vanellope = new();
        public Actor adorabeezle = new();
        [Tooltip("Display the imported FBX rig while inspecting its meshes and bones.")]
        public bool showFbxModels;

        private bool workspaceVisible = true;
        private bool appliedFbxMode;

        private void OnEnable() => RefreshDisplay();

        private void Update()
        {
            if (showFbxModels != appliedFbxMode)
                RefreshDisplay();
        }

        public void ShowModels(bool visible)
        {
            if (visible == workspaceVisible && showFbxModels == appliedFbxMode)
                return;
            workspaceVisible = visible;
            RefreshDisplay();
        }

        public void RefreshDisplay()
        {
            appliedFbxMode = showFbxModels;
            vanellope.ShowModel(workspaceVisible, showFbxModels);
            adorabeezle.ShowModel(workspaceVisible, showFbxModels);
        }
    }
}
