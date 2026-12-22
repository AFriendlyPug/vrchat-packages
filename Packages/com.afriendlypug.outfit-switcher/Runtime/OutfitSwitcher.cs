using System;
using System.Collections.Generic;
using UnityEngine;

namespace Extras.OutfitSwitcher
{
    /// <summary>
    /// Keeps a list of outfits on one avatar, each uploaded as its own VRChat avatar (own blueprint ID).
    /// Lives on a child object of the avatar tagged EditorOnly, so it never ends up in an upload.
    /// All logic is in Editor/OutfitSwitcherEditor.cs.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Extras/Outfit Switcher")]
    public class OutfitSwitcher : MonoBehaviour, VRC.SDKBase.IEditorOnly
    {
        [Serializable]
        public class OutfitObject
        {
            public GameObject obj;

            [Tooltip("Tag the object had when it was added to the list.")]
            public string originalTag = "Untagged";

            [Tooltip("Active state the object had when it was added to the list.")]
            public bool originalActive = true;
        }

        [Serializable]
        public class Outfit
        {
            public string name = "New Outfit";

            [Tooltip("Objects included in this upload. Leave empty for a 'no outfit' / base upload.")]
            public List<OutfitObject> objects = new List<OutfitObject>();

            [Tooltip("VRChat blueprint ID (avtr_...) for this outfit. Empty = uploads as a new avatar.")]
            public string blueprintId = "";

            [Tooltip("Picture shown on the outfit's card. Snapped from the Scene view.")]
            public Texture2D thumbnail;
        }

        public List<Outfit> outfits = new List<Outfit>();

        [Tooltip("Index of the outfit set up for upload. -1 = none picked yet.")]
        public int selectedIndex = -1;

        [Tooltip("Blueprint ID that was on the Pipeline Manager before this tool was set up.")]
        public string originalBlueprintId = "";

        void Reset()
        {
            var pm = GetComponentInParent<VRC.Core.PipelineManager>(true);
            if (pm != null) originalBlueprintId = pm.blueprintId ?? "";
            gameObject.tag = "EditorOnly";
        }
    }
}
