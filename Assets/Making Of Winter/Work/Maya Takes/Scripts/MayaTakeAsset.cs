using UnityEngine;

namespace MakingOfWinter
{
    public sealed class MayaTakeAsset : ScriptableObject
    {
        public GameObject layout;
        public string sampleFile;
        public bool containsMap;
        public int firstFrame;
        public int frameCount;
        public float framesPerSecond = 24;
    }
}
