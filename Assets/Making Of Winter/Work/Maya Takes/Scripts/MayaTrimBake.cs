using System;
using System.Collections.Generic;
using UnityEngine;

namespace MakingOfWinter
{
    /// <summary>
    /// The skin and scalp trims of every take, measured once in the editor, so playback never measures them and
    /// switching takes does not stall. Rebake with Making Of Winter ▸ Bake Take Trims after a take changes.
    /// </summary>
    public sealed class MayaTrimBake : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string key;
            [Tooltip("False: nothing on this surface is trimmed.")]
            public bool trims;
            public bool[] marks;
        }

        public List<Entry> entries = new();
    }
}
