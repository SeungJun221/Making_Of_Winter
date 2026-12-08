using UnityEngine;

namespace MakingOfWinter
{
    public sealed class MayaTakeAsset : ScriptableObject
    {
        [System.Serializable]
        public struct HiddenMapSurface
        {
            public int index;
            public int vertexCount;
        }

        [System.Serializable]
        public struct FbxActor
        {
            public string path;
            public AnimationClip clip;
            public bool isAdorabeezle;
        }

        public GameObject layout;
        public string sampleFile;
        public bool containsMap;
        public HiddenMapSurface[] hiddenMapSurfaces;
        public FbxActor[] fbxActors;
        public int firstFrame;
        public int frameCount;
        public float framesPerSecond = 24;
    }
}
