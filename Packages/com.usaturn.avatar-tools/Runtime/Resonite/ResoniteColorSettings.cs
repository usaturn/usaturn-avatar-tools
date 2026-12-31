using System;
using UnityEngine;

namespace Usaturn.EditorTools.Resonite
{
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class ResoniteColorSettings : MonoBehaviour
#if USATURN_VRCSDK
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public enum Rule
        {
            None = 0,
            TransparentWithoutReflection = 1,
            MatCapOnWhite = 2,
            MaskedAdditiveMatCap = 3
        }

        [Serializable]
        public struct Entry
        {
            public Renderer Renderer;
            public int Slot;
            public int SlotCount;
            public Material Source;
            public Rule Conversion;
        }

        [SerializeField, HideInInspector] private Entry[] entries = Array.Empty<Entry>();

        public Entry[] Entries
        {
            get => entries;
            set => entries = value;
        }
    }
}
