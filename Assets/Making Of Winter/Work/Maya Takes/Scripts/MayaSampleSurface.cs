using UnityEngine;

namespace MakingOfWinter
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class MayaSampleSurface : MonoBehaviour
    {
        public int index;
        public bool excludeFromRender;
    }
}
