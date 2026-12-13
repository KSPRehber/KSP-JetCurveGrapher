using System;
using System.Collections.Generic;
using KSP.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCurveGrapher
{
    /// <summary>
    /// A small popup listing every body with an atmosphere, filtered as you type. Enter picks
    /// the first match. Keyboard control is locked while the search field has focus, so typing
    /// does not fire flight or editor hotkeys.
    /// </summary>
    public sealed class BodyPicker
    {
        readonly GraphWindow owner;
        readonly string lockId;
        PopupDialog popup;
        TMP_InputField field;
        string query = "";
        readonly List<CelestialBody> listed = new List<CelestialBody>();

        public BodyPicker(GraphWindow owner)
        {
            this.owner = owner;
            lockId = "JetCurveGrapher_BodySearch_" + owner.Part.GetInstanceID();
        }

        public bool IsOpen { get { return popup != null; } }
        public string Query { get { return query; } }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            if (IsOpen) return;
            query = "";
            listed.Clear();
            var rows = new List<DialogGUIBase>
            {
                new DialogGUIContentSizer(ContentSizeFitter.FitMode.Unconstrained, ContentSizeFitter.FitMode.PreferredSize, true),
            };
            foreach (CelestialBody b in FlightGlobals.Bodies)
            {
                if (!b.atmosphere) continue;
                CelestialBody body = b;
                listed.Add(body);
                var row = new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.MiddleLeft,
                    new DialogGUIButton(Name(body), () => Pick(body), 130f, 24f, false),
                    new DialogGUILabel(Note(body), 150f));
                row.OptionEnabledCondition = () => Matches(body);
                rows.Add(row);
            }

            var list = new DialogGUIScrollList(new Vector2(310f, 230f), false, true,
                new DialogGUIVerticalLayout(290f, 10f, 2f, new RectOffset(4, 4, 4, 4), TextAnchor.UpperLeft, rows.ToArray()));
            var search = new DialogGUITextInput("", "Search", false, 40, s => s, 310f, 26f);
            var layout = new DialogGUIVerticalLayout(false, false, 4f, new RectOffset(4, 4, 4, 4), TextAnchor.UpperLeft,
                search,
                list,
                new DialogGUIHorizontalLayout(new DialogGUILabel(() => CountText(), true), new DialogGUIFlexibleSpace(),
                    new DialogGUIButton("Cancel", Close, 90f, 26f, false)));

            var dialog = new MultiOptionDialog(lockId, "", "Select body", HighLogic.UISkin, new Rect(0.5f, 0.5f, 340f, 340f), layout);
            popup = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), dialog, false, HighLogic.UISkin, false);
            popup.gameObject.AddComponent<DestroyHook>().OnDestroyed = OnPopupDestroyed;

            field = popup.GetComponentInChildren<TMP_InputField>();
            if (field != null)
            {
                field.onValueChanged.AddListener(v => query = v ?? "");
                field.onSelect.AddListener(_ => Lock());
                field.onDeselect.AddListener(_ => Unlock());
                field.onSubmit.AddListener(_ => PickFirst());
                field.Select();
                field.ActivateInputField();
                Lock();
            }
        }

        public void Close()
        {
            Unlock();
            PopupDialog p = popup;
            popup = null;
            field = null;
            if (p != null) p.Dismiss();
        }

        void OnPopupDestroyed()
        {
            popup = null;
            field = null;
            Unlock();
        }

        /// <summary>Sets the search text as if typed (dev bridge).</summary>
        public void Search(string text)
        {
            if (field != null) field.text = text ?? "";   // fires onValueChanged
            else query = text ?? "";
        }

        public List<string> VisibleNames()
        {
            var names = new List<string>();
            foreach (CelestialBody b in listed) if (Matches(b)) names.Add(b.bodyName);
            return names;
        }

        public bool PickFirst()
        {
            foreach (CelestialBody b in listed)
                if (Matches(b)) { Pick(b); return true; }
            return false;
        }

        void Pick(CelestialBody b)
        {
            owner.SetBody(b);
            Close();
        }

        bool Matches(CelestialBody b)
        {
            string q = query.Trim();
            if (q.Length == 0) return true;
            return Name(b).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || b.bodyName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        string CountText()
        {
            int n = 0;
            foreach (CelestialBody b in listed) if (Matches(b)) n++;
            return n == 0 ? "No match" : n + " of " + listed.Count + " bodies";
        }

        public static string Name(CelestialBody b)
        {
            return b.displayName.LocalizeRemoveGender();
        }

        /// <summary>Parent body for moons; "no oxygen" where intakes will give no air.</summary>
        static string Note(CelestialBody b)
        {
            var parts = new List<string>();
            CelestialBody parent = b.referenceBody;
            if (parent != null && parent != b && parent != FlightGlobals.Bodies[0])
                parts.Add("moon of " + Name(parent));
            if (!b.atmosphereContainsOxygen) parts.Add("no oxygen");
            return string.Join(", ", parts.ToArray());
        }

        void Lock()
        {
            InputLockManager.SetControlLock(ControlTypes.KEYBOARDINPUT, lockId);
        }

        void Unlock()
        {
            InputLockManager.RemoveControlLock(lockId);
        }

        sealed class DestroyHook : MonoBehaviour
        {
            public Action OnDestroyed;
            void OnDestroy() { if (OnDestroyed != null) OnDestroyed(); }
        }
    }
}
