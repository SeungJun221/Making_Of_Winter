using UnityEngine;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    public sealed class SkiLiftTimeJump : Marker
    {
        [Min(0)]
        [Tooltip("How many seconds the ski lift travels off-screen at this cut.")]
        public float elapsedSeconds;
    }
}
