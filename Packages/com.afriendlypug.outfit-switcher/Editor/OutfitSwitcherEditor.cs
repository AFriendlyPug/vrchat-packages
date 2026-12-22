using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;

namespace Extras.OutfitSwitcher
{
    [CustomEditor(typeof(OutfitSwitcher))]
    public class OutfitSwitcherEditor : Editor
    {
        const string EditorOnlyTag = "EditorOnly";
        const string UntaggedTag = "Untagged";

        static readonly Color SelectedColor = new Color(0.35f, 0.85f, 0.45f);
        static readonly Color NoIdColor = new Color(1f, 0.7f, 0.3f);
        static readonly Color IdleColor = new Color(0.5f, 0.5f, 0.5f);

        // ---------- helpers ----------

        public static GameObject AvatarRoot(OutfitSwitcher s)
        {
            var desc = s.GetComponentInParent<VRCAvatarDescriptor>(true);
            return desc != null ? desc.gameObject : null;
        }

        public static PipelineManager Pipeline(OutfitSwitcher s)
        {
            var root = AvatarRoot(s);
            return root != null ? root.GetComponent<PipelineManager>() : null;
        }

        static string GetPipelineId(OutfitSwitcher s)
        {
            var pm = Pipeline(s);
            return pm != null ? (pm.blueprintId ?? "") : "";
        }

        static void SetPipelineId(OutfitSwitcher s, string id)
        {
            var pm = Pipeline(s);
            if (pm == null) return;
            var so = new SerializedObject(pm);
            so.FindProperty("blueprintId").stringValue = id ?? "";
            so.ApplyModifiedProperties();
        }

        static IEnumerable<GameObject> Objects(OutfitSwitcher.Outfit o) =>
            o.objects.Where(e => e != null && e.obj != null).Select(e => e.obj);

        static OutfitSwitcher.OutfitObject MakeEntry(OutfitSwitcher s, GameObject g)
        {
            // Copy originals from an existing entry: the switcher may already have changed g's tag and active state.
            var known = g == null ? null : s.outfits.SelectMany(o => o.objects).FirstOrDefault(e => e != null && e.obj == g);
            return new OutfitSwitcher.OutfitObject
            {
                obj = g,
                originalTag = known?.originalTag ?? (g != null ? g.tag : UntaggedTag),
                originalActive = known?.originalActive ?? (g == null || g.activeSelf),
            };
        }

        static void PutBack(OutfitSwitcher.OutfitObject e)
        {
            Undo.RecordObject(e.obj, "Restore outfit object");
            e.obj.tag = string.IsNullOrEmpty(e.originalTag) ? UntaggedTag : e.originalTag;
            e.obj.SetActive(e.originalActive);
        }

        /// <summary>Puts a removed entry's object back to its original state, unless another outfit still lists it.</summary>
        static void Release(OutfitSwitcher s, OutfitSwitcher.OutfitObject e)
        {
            if (e == null || e.obj == null || s.outfits.SelectMany(Objects).Contains(e.obj)) return;
            PutBack(e);
        }

        static bool UnderEditorOnly(GameObject g)
        {
            for (var t = g.transform.parent; t != null; t = t.parent)
                if (t.CompareTag(EditorOnlyTag)) return true;
            return false;
        }

        /// <summary>
        /// If the selected outfit has no ID yet but the Pipeline Manager has one (e.g. right after a first
        /// upload), remember it on the outfit. Returns true if something changed.
        /// </summary>
        public static bool CaptureUploadedId(OutfitSwitcher s)
        {
            if (s == null || s.selectedIndex < 0 || s.selectedIndex >= s.outfits.Count) return false;
            var outfit = s.outfits[s.selectedIndex];
            var pid = GetPipelineId(s);
            if (!string.IsNullOrEmpty(outfit.blueprintId) || string.IsNullOrEmpty(pid)) return false;
            // Don't steal an ID that already belongs to another outfit.
            if (s.outfits.Any(o => o != outfit && o.blueprintId == pid)) return false;

            Undo.RecordObject(s, "Remember outfit blueprint ID");
            outfit.blueprintId = pid;
            EditorUtility.SetDirty(s);
            EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
            Debug.Log($"[Outfit Switcher] Remembered blueprint ID {pid} for outfit '{outfit.name}'.", s);
            return true;
        }

        public static void SelectOutfit(OutfitSwitcher s, int index)
        {
            if (index < 0 || index >= s.outfits.Count) return;

            // Remember an ID from a first upload of the previous outfit before we switch away.
            CaptureUploadedId(s);

            Undo.SetCurrentGroupName("Select outfit for upload");
            int group = Undo.GetCurrentGroup();

            Undo.RecordObject(s, "Select outfit");
            s.selectedIndex = index;
            ApplySelection(s);

            EditorUtility.SetDirty(s);
            EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
            Undo.CollapseUndoOperations(group);
            OutfitSwitcherHierarchy.Refresh();
        }

        /// <summary>Sets tags, active state and Pipeline ID to match the picked outfit. Does nothing if none is picked.</summary>
        static void ApplySelection(OutfitSwitcher s)
        {
            bool wasPeeking = PeekIndex(s) >= 0;
            SessionState.EraseInt(PeekKey(s)); // applying the real pick always ends a peek
            if (s.selectedIndex < 0 || s.selectedIndex >= s.outfits.Count) { if (wasPeeking) PutBackAll(s); return; }
            var chosen = new HashSet<GameObject>(Objects(s.outfits[s.selectedIndex]));
            foreach (var g in new HashSet<GameObject>(s.outfits.SelectMany(Objects)))
            {
                Undo.RecordObject(g, "Select outfit");
                bool on = chosen.Contains(g); // objects shared between outfits stay in if the chosen one uses them
                g.tag = on ? UntaggedTag : EditorOnlyTag;
                g.SetActive(on);
            }
            SetPipelineId(s, s.outfits[s.selectedIndex].blueprintId);
        }

        static string PeekKey(OutfitSwitcher s) => $"OutfitSwitcher.Peek.{s.GetInstanceID()}";
        public static int PeekIndex(OutfitSwitcher s) => SessionState.GetInt(PeekKey(s), -1);

        /// <summary>Shows an outfit in the Scene by switching objects on/off only. Tags and Pipeline ID stay, so the upload is unchanged once the peek ends.</summary>
        static void Peek(OutfitSwitcher s, int i)
        {
            var show = new HashSet<GameObject>(Objects(s.outfits[i]));
            foreach (var g in new HashSet<GameObject>(s.outfits.SelectMany(Objects))) g.SetActive(show.Contains(g));
            SessionState.SetInt(PeekKey(s), i);
        }

        /// <summary>Ends every peek. Runs before scene saves and VRChat builds, so a peek never ships.</summary>
        public static void EndAllPeeks()
        {
            foreach (var s in Resources.FindObjectsOfTypeAll<OutfitSwitcher>())
                if (s != null && !EditorUtility.IsPersistent(s) && s.gameObject.scene.IsValid() && PeekIndex(s) >= 0) ApplySelection(s);
        }

        static void PutBackAll(OutfitSwitcher s)
        {
            var done = new HashSet<GameObject>();
            foreach (var e in s.outfits.SelectMany(o => o.objects))
                if (e != null && e.obj != null && done.Add(e.obj)) PutBack(e);
        }

        /// <summary>After any list edit: re-apply the picked outfit so tags always match the lists.</summary>
        static void Changed(OutfitSwitcher s)
        {
            ApplySelection(s);
            EditorUtility.SetDirty(s);
            OutfitSwitcherHierarchy.Refresh();
        }

        static void RestoreOriginals(OutfitSwitcher s)
        {
            Undo.SetCurrentGroupName("Restore outfit tags");
            int group = Undo.GetCurrentGroup();
            Undo.RecordObject(s, "Restore outfit tags");
            SessionState.EraseInt(PeekKey(s));
            PutBackAll(s);
            s.selectedIndex = -1;
            SetPipelineId(s, s.originalBlueprintId); // otherwise the next upload overwrites the last picked outfit
            EditorUtility.SetDirty(s);
            EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
            Undo.CollapseUndoOperations(group);
            OutfitSwitcherHierarchy.Refresh();
        }

        /// <summary>Adds a new outfit containing the given objects (none = 'no outfit' entry).</summary>
        static void AddOutfit(OutfitSwitcher s, params GameObject[] objs)
        {
            objs = objs?.Where(g => g != null).Distinct().ToArray() ?? new GameObject[0];
            Undo.RecordObject(s, "Add outfit");
            var o = new OutfitSwitcher.Outfit
            {
                name = objs.Length == 0 ? "No outfit (base)" : objs[0].name,
            };
            foreach (var g in objs) o.objects.Add(MakeEntry(s, g));
            s.outfits.Add(o);
            Changed(s);
        }

        static void AddObjectsTo(OutfitSwitcher s, OutfitSwitcher.Outfit o, IEnumerable<GameObject> objs)
        {
            Undo.RecordObject(s, "Add objects to outfit");
            foreach (var g in objs)
                if (g != null && !o.objects.Any(e => e.obj == g))
                    o.objects.Add(MakeEntry(s, g));
            Changed(s);
        }

        static void SetObject(OutfitSwitcher s, OutfitSwitcher.Outfit o, int j, GameObject g)
        {
            Undo.RecordObject(s, "Change outfit object");
            var old = o.objects[j];
            o.objects[j] = MakeEntry(s, g);
            Release(s, old);
            Changed(s);
        }

        static void RemoveObject(OutfitSwitcher s, OutfitSwitcher.Outfit o, int j)
        {
            Undo.RecordObject(s, "Remove outfit object");
            var old = o.objects[j];
            o.objects.RemoveAt(j);
            Release(s, old);
            Changed(s);
        }

        static void DuplicateOutfit(OutfitSwitcher s, int i)
        {
            Undo.RecordObject(s, "Duplicate outfit");
            var src = s.outfits[i];
            var copy = new OutfitSwitcher.Outfit { name = src.name + " copy" }; // no ID: a copy must not overwrite the original's avatar
            foreach (var g in Objects(src)) copy.objects.Add(MakeEntry(s, g));
            s.outfits.Insert(i + 1, copy);
            if (s.selectedIndex > i) s.selectedIndex++;
            Changed(s);
        }

        static void MoveOutfit(OutfitSwitcher s, int from, int to)
        {
            if (from == to || from < 0 || from >= s.outfits.Count || to < 0 || to >= s.outfits.Count) return;
            ApplySelection(s); // a peek is stored by index, so end it first
            Undo.RecordObject(s, "Move outfit");
            var sel = s.selectedIndex >= 0 && s.selectedIndex < s.outfits.Count ? s.outfits[s.selectedIndex] : null;
            var folds = Enumerable.Range(0, s.outfits.Count).Select(k => SessionState.GetBool(FoldKey(s, k), false)).ToList();
            var o = s.outfits[from]; s.outfits.RemoveAt(from); s.outfits.Insert(to, o);
            var f = folds[from]; folds.RemoveAt(from); folds.Insert(to, f);
            for (int k = 0; k < folds.Count; k++) SessionState.SetBool(FoldKey(s, k), folds[k]);
            s.selectedIndex = sel != null ? s.outfits.IndexOf(sel) : -1;
            EditorUtility.SetDirty(s);
            OutfitSwitcherHierarchy.Refresh();
        }

        // Fixed folder in the project, not the package: package updates replace the package folder.
        const string ThumbFolder = "Assets/Extras/Other/OutfitSwitcher/Thumbnails";
        const int ThumbSize = 256;

        /// <summary>Renders the Scene view camera with outfit i showing and saves it as the outfit's thumbnail.</summary>
        static void SnapThumbnail(OutfitSwitcher s, int i)
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null || view.camera == null) { Debug.LogWarning("[Outfit Switcher] Open a Scene view to snap a thumbnail."); return; }

            int peekBefore = PeekIndex(s);
            bool needPeek = i != s.selectedIndex;
            if (needPeek) Peek(s, i); else if (peekBefore >= 0) ApplySelection(s);

            var cam = view.camera;
            var rt = RenderTexture.GetTemporary(ThumbSize, ThumbSize, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prevTarget = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = prevTarget;
            var prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(ThumbSize, ThumbSize, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, ThumbSize, ThumbSize), 0, 0);
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);
            var png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);

            if (peekBefore >= 0) Peek(s, peekBefore); else if (needPeek) ApplySelection(s);

            var o = s.outfits[i];
            var path = o.thumbnail != null ? AssetDatabase.GetAssetPath(o.thumbnail) : "";
            if (!path.StartsWith(ThumbFolder + "/")) // never overwrite an image the user picked from elsewhere
            {
                Directory.CreateDirectory(ThumbFolder);
                path = $"{ThumbFolder}/{System.Guid.NewGuid():N}.png";
            }
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path);
            Undo.RecordObject(s, "Snap outfit thumbnail");
            o.thumbnail = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            EditorUtility.SetDirty(s);
        }

        const string MoveKey = "OutfitSwitcher.Move";
        static int _pressedHandle = -1;

        /// <summary>Drag handle on a card. Dragging it starts an internal drag carrying the outfit index.</summary>
        static void DragHandle(OutfitSwitcher.Outfit o, int i)
        {
            var r = GUILayoutUtility.GetRect(14, 28, GUILayout.Width(14), GUILayout.Height(28));
            GUI.Label(r, new GUIContent("≡", "Drag to reorder"), EditorStyles.centeredGreyMiniLabel);
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Pan);
            var ev = Event.current;
            if (ev.type == EventType.MouseDown && r.Contains(ev.mousePosition)) { _pressedHandle = i; ev.Use(); }
            else if (ev.type == EventType.MouseDrag && _pressedHandle == i)
            {
                _pressedHandle = -1;
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = new Object[0];
                DragAndDrop.SetGenericData(MoveKey, i);
                DragAndDrop.StartDrag(o.name);
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp) _pressedHandle = -1;
        }

        /// <summary>Returns the index of an outfit dropped on rect by its drag handle, else -1.</summary>
        static int HandleMove(Rect rect)
        {
            var ev = Event.current;
            if ((ev.type != EventType.DragUpdated && ev.type != EventType.DragPerform) || !rect.Contains(ev.mousePosition)
                || !(DragAndDrop.GetGenericData(MoveKey) is int from)) return -1;
            DragAndDrop.visualMode = DragAndDropVisualMode.Move;
            bool perform = ev.type == EventType.DragPerform;
            if (perform) { DragAndDrop.AcceptDrag(); DragAndDrop.SetGenericData(MoveKey, null); }
            ev.Use();
            return perform ? from : -1;
        }

        const string SearchKey = "OutfitSwitcher.Search";

        static string FoldKey(OutfitSwitcher s, int i) => $"OutfitSwitcher.{s.GetInstanceID()}.{i}";

        static void RemoveOutfit(OutfitSwitcher s, int i)
        {
            Undo.RecordObject(s, "Remove outfit");
            var removed = s.outfits[i];
            s.outfits.RemoveAt(i);
            if (s.selectedIndex == i) { s.selectedIndex = -1; SetPipelineId(s, ""); }
            else if (s.selectedIndex > i) s.selectedIndex--;
            foreach (var e in removed.objects) Release(s, e);
            Changed(s);
        }

        static GameObject[] InAvatar(OutfitSwitcher s, GameObject avatar, IEnumerable<GameObject> objs) =>
            objs.Where(g => g != null && g.scene == s.gameObject.scene && g.transform.IsChildOf(avatar.transform)
                            && g != avatar && g != s.gameObject).Distinct().ToArray();

        /// <summary>Handles a Hierarchy drag over rect. Returns the dropped avatar objects on release, else null.</summary>
        static GameObject[] HandleDrop(Rect rect, OutfitSwitcher s, GameObject avatar)
        {
            var ev = Event.current;
            if ((ev.type != EventType.DragUpdated && ev.type != EventType.DragPerform) || !rect.Contains(ev.mousePosition)) return null;
            var objs = InAvatar(s, avatar, DragAndDrop.objectReferences.OfType<GameObject>());
            if (objs.Length == 0) return null;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            bool perform = ev.type == EventType.DragPerform;
            if (perform) DragAndDrop.AcceptDrag();
            ev.Use();
            return perform ? objs : null;
        }

        // ---------- Hierarchy right-click ----------

        /// <summary>Right-click an avatar in the Hierarchy: adds an EditorOnly child with the switcher, or opens the existing one.</summary>
        [MenuItem("GameObject/Add Outfit Switcher", false, 10)]
        static void AddSwitcherMenu(MenuCommand cmd)
        {
            var picked = cmd.context as GameObject ?? Selection.activeGameObject;
            var desc = picked != null ? picked.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (desc == null) return;

            var s = desc.GetComponentInChildren<OutfitSwitcher>(true);
            if (s == null)
            {
                var go = new GameObject("Outfit Switcher");
                Undo.RegisterCreatedObjectUndo(go, "Add Outfit Switcher");
                go.transform.SetParent(desc.transform, false); // parent first: Reset() reads the Pipeline ID from the avatar
                s = Undo.AddComponent<OutfitSwitcher>(go);
            }
            Selection.activeGameObject = s.gameObject;
            OutfitSwitcherWindow.Open(s);
        }

        [MenuItem("GameObject/Add Outfit Switcher", true)]
        static bool CanAddSwitcher() =>
            Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) != null;

        // ---------- self-test ----------

        /// <summary>Builds a throwaway avatar in a temporary scene and checks what each action ships.</summary>
        [MenuItem("Tools/Outfit Switcher Self-Test")]
        static void SelfTest()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var fails = new List<string>();
            void Check(bool ok, string what) { if (!ok) fails.Add(what); }
            bool Off(GameObject g) => g.CompareTag(EditorOnlyTag) && !g.activeSelf;
            bool On(GameObject g) => g.CompareTag(UntaggedTag) && g.activeSelf;
            try
            {
                var root = new GameObject("Avatar");
                SceneManager.MoveGameObjectToScene(root, scene);
                root.AddComponent<VRCAvatarDescriptor>();
                var pm = root.GetComponent<PipelineManager>();
                if (pm == null) pm = root.AddComponent<PipelineManager>();
                GameObject Child(string n, Transform parent) { var g = new GameObject(n); g.transform.SetParent(parent); return g; }
                var jacket = Child("Jacket", root.transform);
                var hood = Child("Hood", jacket.transform);
                var shoes = Child("Shoes", root.transform);
                var s = Child("Switcher", root.transform).AddComponent<OutfitSwitcher>();
                s.originalBlueprintId = "avtr_orig";

                AddOutfit(s, jacket, shoes); s.outfits[0].blueprintId = "avtr_a";
                AddOutfit(s, hood, shoes);   s.outfits[1].blueprintId = "avtr_b";

                SelectOutfit(s, 0);
                Check(On(jacket) && On(shoes) && Off(hood), "pick A sets tags");
                Check(pm.blueprintId == "avtr_a", "pick A sets Pipeline ID");

                Peek(s, 1);
                Check(!jacket.activeSelf && hood.activeSelf && jacket.CompareTag(UntaggedTag) && hood.CompareTag(EditorOnlyTag) && pm.blueprintId == "avtr_a",
                    "peek changes only on/off, not tags or Pipeline ID");
                ApplySelection(s);
                Check(PeekIndex(s) == -1 && On(jacket) && Off(hood), "ending peek restores the pick");

                MoveOutfit(s, 0, 1);
                Check(s.outfits[1].blueprintId == "avtr_a" && s.selectedIndex == 1, "move keeps the pick on the same outfit");
                MoveOutfit(s, 1, 0);

                SelectOutfit(s, 1);
                Check(Off(jacket) && On(shoes) && On(hood), "pick B sets tags");
                Check(UnderEditorOnly(hood), "nested object under excluded parent is detected");

                var hat = Child("Hat", root.transform);
                AddObjectsTo(s, s.outfits[0], new[] { hat });
                Check(Off(hat), "object added to another outfit after pick is excluded");

                AddObjectsTo(s, s.outfits[1], new[] { hat });
                var hatEntry = s.outfits[1].objects.Last();
                Check(hatEntry.originalTag == UntaggedTag && hatEntry.originalActive, "re-added object keeps real original");
                Check(On(hat), "object added to picked outfit is included");

                DuplicateOutfit(s, 0);
                Check(s.outfits.Count == 3 && s.outfits[1].blueprintId == "" && s.outfits[1].objects.Count == s.outfits[0].objects.Count && s.selectedIndex == 2,
                    "duplicate copies objects, leaves ID empty, keeps the pick");
                RemoveOutfit(s, 1);

                RemoveObject(s, s.outfits[0], 0); // jacket, only in A
                Check(On(jacket), "removed object is put back");

                RemoveOutfit(s, 1); // picked outfit B
                Check(s.selectedIndex == -1 && pm.blueprintId == "", "removing picked outfit clears Pipeline ID");
                Check(On(hood), "objects of removed outfit are put back");

                SelectOutfit(s, 0);
                RestoreOriginals(s);
                Check(pm.blueprintId == "avtr_orig", "restore puts back original Pipeline ID");
                Check(On(shoes) && On(hat), "restore puts back objects");
            }
            catch (System.Exception ex) { fails.Add("threw: " + ex); }
            finally { EditorSceneManager.CloseScene(scene, true); }

            if (fails.Count == 0) Debug.Log("[Outfit Switcher] Self-test passed.");
            else Debug.LogError("[Outfit Switcher] Self-test FAILED:\n- " + string.Join("\n- ", fails));
        }

        // ---------- GUI ----------

        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("Open Outfit Switcher window", GUILayout.Height(28)))
                OutfitSwitcherWindow.Open((OutfitSwitcher)target);
        }

        /// <summary>Full switcher UI, drawn by <see cref="OutfitSwitcherWindow"/>.</summary>
        public static void DrawGUI(OutfitSwitcher s)
        {
            var avatar = AvatarRoot(s);
            var pm = Pipeline(s);
            if (avatar == null || pm == null)
            {
                EditorGUILayout.HelpBox("Put this on an object under an avatar that has a VRC Avatar Descriptor and Pipeline Manager.", MessageType.Error);
                return;
            }
            if (!s.CompareTag(EditorOnlyTag))
            {
                EditorGUILayout.HelpBox("This object should be tagged EditorOnly so the switcher is never uploaded.", MessageType.Warning);
                if (GUILayout.Button("Tag EditorOnly")) { Undo.RecordObject(s.gameObject, "Tag"); s.gameObject.tag = EditorOnlyTag; }
            }

            var picked = InAvatar(s, avatar, Selection.gameObjects);
            System.Action later = null; // list changes run after drawing, so the layout stays the same within one event

            // ----- Toolbar -----
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button(picked.Length > 0 ? $"+ New outfit from selection ({picked.Length})" : "+ New empty outfit", EditorStyles.toolbarButton))
                    later = () => AddOutfit(s, picked);
                if (GUILayout.Button("Expand all", EditorStyles.toolbarButton))
                    for (int i = 0; i < s.outfits.Count; i++) SessionState.SetBool(FoldKey(s, i), true);
                if (GUILayout.Button("Collapse all", EditorStyles.toolbarButton))
                    for (int i = 0; i < s.outfits.Count; i++) SessionState.SetBool(FoldKey(s, i), false);
                GUILayout.FlexibleSpace();
                SessionState.SetString(SearchKey, GUILayout.TextField(SessionState.GetString(SearchKey, ""), EditorStyles.toolbarSearchField, GUILayout.Width(140)));
                if (GUILayout.Button("Restore originals", EditorStyles.toolbarButton))
                    later = () => RestoreOriginals(s);
            }
            EditorGUILayout.Space(2);

            // ----- Current target banner -----
            var pid = GetPipelineId(s);
            bool hasSel = s.selectedIndex >= 0 && s.selectedIndex < s.outfits.Count;
            var prevBg = GUI.backgroundColor;
            GUI.backgroundColor = hasSel ? SelectedColor : NoIdColor;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUI.backgroundColor = prevBg;
                var big = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
                EditorGUILayout.LabelField(hasSel ? $"Uploading as:  {s.outfits[s.selectedIndex].name}" : "No outfit picked yet", big, GUILayout.Height(20));
                EditorGUILayout.LabelField("Avatar", avatar.name);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("Pipeline ID", string.IsNullOrEmpty(pid) ? "(empty: uploads as a NEW avatar)" : pid);
                    GUI.enabled = !string.IsNullOrEmpty(pid);
                    if (GUILayout.Button("Copy", EditorStyles.miniButton, GUILayout.Width(44))) EditorGUIUtility.systemCopyBuffer = pid;
                    GUI.enabled = true;
                }
            }
            GUI.backgroundColor = prevBg;

            int peek = PeekIndex(s);
            if (peek >= 0 && peek < s.outfits.Count)
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"Peeking at '{s.outfits[peek].name}'. Only the Scene changes; it ends on save or build.", EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("End peek", GUILayout.Width(80))) ApplySelection(s);
                }

            if (hasSel && GUILayout.Button("Open VRChat SDK to upload", GUILayout.Height(24))
                && !EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel"))
                Debug.LogWarning("[Outfit Switcher] Could not open 'VRChat SDK/Show Control Panel'.");

            if (hasSel)
            {
                var sel = s.outfits[s.selectedIndex];
                if (!string.IsNullOrEmpty(sel.blueprintId) && sel.blueprintId != pid)
                    EditorGUILayout.HelpBox("The Pipeline Manager ID doesn't match this outfit's saved ID. Press Select again to re-apply it.", MessageType.Warning);
                var dupe = s.outfits.FirstOrDefault(o => o != sel && !string.IsNullOrEmpty(pid) && o.blueprintId == pid);
                if (dupe != null)
                    EditorGUILayout.HelpBox($"The Pipeline ID belongs to '{dupe.name}'. Uploading now would overwrite that avatar.", MessageType.Error);
                var buried = Objects(sel).Where(UnderEditorOnly).Select(g => g.name).ToArray();
                if (buried.Length > 0)
                    EditorGUILayout.HelpBox($"These objects sit under an EditorOnly parent and will be stripped from the upload: {string.Join(", ", buried)}", MessageType.Error);
            }

            EditorGUILayout.Space();

            // ----- Outfit list (foldout cards; drag objects from the Hierarchy onto a card to add them) -----
            int removeAt = -1, selectAt = -1, dropAt = -1, dupAt = -1, moveFrom = -1, moveTo = -1, snapAt = -1;
            string search = SessionState.GetString(SearchKey, "");
            var eye = EditorGUIUtility.IconContent("animationvisibilitytoggleon");
            eye.tooltip = "Peek: show this outfit in the Scene without changing the upload";
            var dupIcon = EditorGUIUtility.IconContent(EditorGUIUtility.isProSkin ? "d_TreeEditor.Duplicate" : "TreeEditor.Duplicate");
            dupIcon.tooltip = "Duplicate outfit";
            var dotOn = new GUIStyle(EditorStyles.label) { normal = { textColor = SelectedColor } };
            var dotOff = new GUIStyle(EditorStyles.label) { normal = { textColor = IdleColor } };
            GameObject[] dropped = null;
            var cardTitle = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
            for (int i = 0; i < s.outfits.Count; i++)
            {
                var o = s.outfits[i];
                if (search.Length > 0 && o.name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool isSel = i == s.selectedIndex;
                string foldKey = FoldKey(s, i);
                GUI.backgroundColor = isSel ? SelectedColor : prevBg;
                using (var card = new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    GUI.backgroundColor = prevBg;
                    bool open;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DragHandle(o, i);
                        if (o.thumbnail != null)
                            GUI.DrawTexture(GUILayoutUtility.GetRect(28, 28, GUILayout.Width(28), GUILayout.Height(28)), o.thumbnail, ScaleMode.ScaleAndCrop);
                        open = EditorGUILayout.Foldout(SessionState.GetBool(foldKey, false), isSel ? "▶ " + o.name : o.name, true, cardTitle);
                        SessionState.SetBool(foldKey, open);
                        if (!isSel)
                        {
                            bool peeking = PeekIndex(s) == i;
                            if (GUILayout.Toggle(peeking, eye, "Button", GUILayout.Width(30), GUILayout.Height(28)) != peeking)
                            {
                                if (peeking) ApplySelection(s); else Peek(s, i);
                            }
                        }
                        GUI.enabled = !isSel;
                        if (GUILayout.Button(isSel ? "Upload target" : "Select for upload", GUILayout.Width(160), GUILayout.Height(28))) selectAt = i;
                        GUI.enabled = true;
                        if (GUILayout.Button(dupIcon, GUILayout.Width(26), GUILayout.Height(28))) dupAt = i;
                        if (GUILayout.Button(new GUIContent("✕", "Remove outfit"), GUILayout.Width(22), GUILayout.Height(28))) removeAt = i;
                    }
                    int n = o.objects.Count(e => e != null && e.obj != null);
                    string count = n == 0 ? "No objects (base avatar)" : n == 1 ? "1 object" : n + " objects";
                    string idText = string.IsNullOrEmpty(o.blueprintId) ? "new avatar on first upload" : o.blueprintId;
                    EditorGUILayout.LabelField($"{count}  ·  {idText}", EditorStyles.miniLabel);

                    if (open)
                    {
                        EditorGUI.BeginChangeCheck();
                        var name = EditorGUILayout.TextField("Name", o.name);
                        var id = EditorGUILayout.DelayedTextField("Blueprint ID", o.blueprintId).Trim();
                        if (EditorGUI.EndChangeCheck())
                        {
                            Undo.RecordObject(s, "Edit outfit");
                            o.name = name;
                            o.blueprintId = id;
                            if (isSel) SetPipelineId(s, id);
                            EditorUtility.SetDirty(s);
                        }
                        if (!string.IsNullOrEmpty(pid) && pid != o.blueprintId && GUILayout.Button("Use current Pipeline ID", EditorStyles.miniButton))
                        {
                            Undo.RecordObject(s, "Use Pipeline ID");
                            o.blueprintId = pid;
                            EditorUtility.SetDirty(s);
                        }

                        int removeObj = -1;
                        for (int j = 0; j < o.objects.Count; j++)
                        {
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                var cur = o.objects[j].obj;
                                bool ships = cur != null && !cur.CompareTag(EditorOnlyTag) && !UnderEditorOnly(cur);
                                GUILayout.Label(new GUIContent("●", ships ? "In the next upload" : "Stripped from the next upload"), ships ? dotOn : dotOff, GUILayout.Width(14));
                                EditorGUI.BeginChangeCheck();
                                var g = (GameObject)EditorGUILayout.ObjectField(cur, typeof(GameObject), true);
                                if (EditorGUI.EndChangeCheck()) SetObject(s, o, j, g);
                                if (GUILayout.Button("−", GUILayout.Width(22))) removeObj = j;
                            }
                        }
                        if (removeObj >= 0) RemoveObject(s, o, removeObj);

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUI.enabled = picked.Length > 0;
                            if (GUILayout.Button($"+ Add selected ({picked.Length})", EditorStyles.miniButton))
                                AddObjectsTo(s, o, picked);
                            GUI.enabled = true;
                            if (GUILayout.Button("+ Empty slot", EditorStyles.miniButton, GUILayout.Width(90)))
                            {
                                Undo.RecordObject(s, "Add outfit object slot");
                                o.objects.Add(new OutfitSwitcher.OutfitObject());
                                EditorUtility.SetDirty(s);
                            }
                        }
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (o.thumbnail != null)
                                GUI.DrawTexture(GUILayoutUtility.GetRect(96, 96, GUILayout.Width(96), GUILayout.Height(96)), o.thumbnail, ScaleMode.ScaleAndCrop);
                            using (new EditorGUILayout.VerticalScope())
                            {
                                EditorGUI.BeginChangeCheck();
                                var pickedThumb = (Texture2D)EditorGUILayout.ObjectField("Thumbnail", o.thumbnail, typeof(Texture2D), false);
                                if (EditorGUI.EndChangeCheck())
                                {
                                    Undo.RecordObject(s, "Pick outfit thumbnail");
                                    o.thumbnail = pickedThumb;
                                    EditorUtility.SetDirty(s);
                                }
                                if (GUILayout.Button("Snap thumbnail from Scene view", EditorStyles.miniButton)) snapAt = i;
                                if (o.thumbnail != null && GUILayout.Button("Clear thumbnail", EditorStyles.miniButton))
                                {
                                    Undo.RecordObject(s, "Clear outfit thumbnail");
                                    o.thumbnail = null;
                                    EditorUtility.SetDirty(s);
                                }
                            }
                        }
                        EditorGUILayout.LabelField("Drag objects from the Hierarchy onto this card to add them.", EditorStyles.centeredGreyMiniLabel);
                    }

                    if (Event.current.type == EventType.Repaint)
                        EditorGUI.DrawRect(new Rect(card.rect.x, card.rect.y, 4, card.rect.height),
                            isSel ? SelectedColor : string.IsNullOrEmpty(o.blueprintId) ? NoIdColor : IdleColor);
                    int from = HandleMove(card.rect);
                    if (from >= 0) { moveFrom = from; moveTo = i; }
                    var got = HandleDrop(card.rect, s, avatar);
                    if (got != null) { dropAt = i; dropped = got; }
                }
                GUI.backgroundColor = prevBg;
            }

            if (selectAt >= 0) SelectOutfit(s, selectAt);
            if (removeAt >= 0) RemoveOutfit(s, removeAt);
            if (dupAt >= 0) DuplicateOutfit(s, dupAt);
            if (moveFrom >= 0) MoveOutfit(s, moveFrom, moveTo);
            if (snapAt >= 0) SnapThumbnail(s, snapAt);
            if (dropAt >= 0)
            {
                AddObjectsTo(s, s.outfits[dropAt], dropped);
                SessionState.SetBool(FoldKey(s, dropAt), true);
            }

            // ----- Add / restore -----
            EditorGUILayout.Space();
            var zone = GUILayoutUtility.GetRect(0, 44, GUILayout.ExpandWidth(true));
            GUI.Box(zone, "Drop objects here to make a new outfit", new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter, fontSize = 12 });
            var newOutfit = HandleDrop(zone, s, avatar);

            if (!string.IsNullOrEmpty(s.originalBlueprintId))
                EditorGUILayout.LabelField("ID before setup", s.originalBlueprintId, EditorStyles.miniLabel);

            const string helpKey = "OutfitSwitcher.Help";
            bool help = EditorGUILayout.Foldout(SessionState.GetBool(helpKey, false), "How it works", true);
            SessionState.SetBool(helpKey, help);
            if (help) EditorGUILayout.HelpBox(
                "Drag objects from the Hierarchy onto a card, or onto the box above to make a new outfit. " +
                "Pick an outfit, then build/upload from the VRChat SDK panel as usual. Objects that only belong to other outfits are tagged EditorOnly and stripped from the build. " +
                "An object listed in several outfits is kept whenever one of them is selected. After a first upload the new ID is remembered on the selected outfit automatically.", MessageType.Info);

            if (newOutfit != null) AddOutfit(s, newOutfit);
            later?.Invoke();
        }
    }

    /// <summary>Dockable window for the switcher (Tools > Outfit Switcher).</summary>
    public class OutfitSwitcherWindow : EditorWindow
    {
        OutfitSwitcher _target;
        Vector2 _scroll;

        [MenuItem("Tools/Outfit Switcher")]
        public static void ShowWindow() => Open(null);

        public static void Open(OutfitSwitcher s)
        {
            var w = GetWindow<OutfitSwitcherWindow>("Outfit Switcher");
            if (s != null) w._target = s;
            w.Show();
        }

        static OutfitSwitcher[] SceneSwitchers() =>
            Resources.FindObjectsOfTypeAll<OutfitSwitcher>()
                .Where(s => s != null && !EditorUtility.IsPersistent(s) && s.gameObject.scene.IsValid())
                .ToArray();

        void OnEnable()
        {
            Selection.selectionChanged += Repaint;
            EditorApplication.hierarchyChanged += Repaint;
            Undo.undoRedoPerformed += Repaint;
        }

        void OnDisable()
        {
            Selection.selectionChanged -= Repaint;
            EditorApplication.hierarchyChanged -= Repaint;
            Undo.undoRedoPerformed -= Repaint;
        }

        void OnGUI()
        {
            var all = SceneSwitchers();
            if (all.Length == 0)
            {
                EditorGUILayout.HelpBox("No Outfit Switcher in the open scenes. Add an Outfit Switcher component to an EditorOnly child of your avatar.", MessageType.Info);
                return;
            }
            if (_target == null || !all.Contains(_target)) _target = all[0];

            if (all.Length > 1)
            {
                int cur = System.Array.IndexOf(all, _target);
                var names = all.Select(s => { var a = OutfitSwitcherEditor.AvatarRoot(s); return a != null ? a.name : s.name; }).ToArray();
                int pick = EditorGUILayout.Popup("Avatar", cur, names);
                if (pick != cur) _target = all[pick];
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            OutfitSwitcherEditor.DrawGUI(_target);
            EditorGUILayout.EndScrollView();
        }
    }

    /// <summary>Marks outfit objects in the Hierarchy: green = in the upload, grey = excluded.</summary>
    [InitializeOnLoad]
    public static class OutfitSwitcherHierarchy
    {
        static readonly Dictionary<int, bool> Marks = new Dictionary<int, bool>();

        static OutfitSwitcherHierarchy()
        {
            EditorApplication.hierarchyWindowItemOnGUI += OnItem;
            EditorApplication.hierarchyChanged += Refresh;
            EditorSceneManager.sceneOpened += (_, __) => Refresh();
            EditorSceneManager.sceneSaving += (_, __) => OutfitSwitcherEditor.EndAllPeeks();
            EditorApplication.delayCall += Refresh;
        }

        public static void Refresh()
        {
            Marks.Clear();
            foreach (var s in Resources.FindObjectsOfTypeAll<OutfitSwitcher>())
            {
                if (s == null || EditorUtility.IsPersistent(s) || !s.gameObject.scene.IsValid()) continue;
                for (int i = 0; i < s.outfits.Count; i++)
                    foreach (var e in s.outfits[i].objects)
                    {
                        if (e == null || e.obj == null) continue;
                        int key = e.obj.GetInstanceID();
                        bool on = i == s.selectedIndex;
                        Marks[key] = Marks.TryGetValue(key, out var prev) ? prev || on : on;
                    }
                // Pick up the ID the SDK writes after a first upload.
                OutfitSwitcherEditor.CaptureUploadedId(s);
            }
            EditorApplication.RepaintHierarchyWindow();
        }

        static GUIStyle _on, _off;

        static void OnItem(int id, Rect rect)
        {
            if (!Marks.TryGetValue(id, out bool selected)) return;
            if (_on == null)
            {
                _on = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleRight, normal = { textColor = new Color(0.35f, 0.9f, 0.45f) } };
                _off = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, normal = { textColor = new Color(0.6f, 0.6f, 0.6f) } };
            }
            GUI.Label(rect, selected ? "▶ UPLOAD OUTFIT" : "outfit (excluded)", selected ? _on : _off);
        }
    }

    /// <summary>Ends any peek before the VRChat SDK builds, so the upload always matches the picked outfit.</summary>
    public class OutfitSwitcherBuildHook : IVRCSDKBuildRequestedCallback
    {
        public int callbackOrder => -100;

        public bool OnBuildRequested(VRCSDKRequestedBuildType requestedBuildType)
        {
            OutfitSwitcherEditor.EndAllPeeks();
            return true;
        }
    }
}
