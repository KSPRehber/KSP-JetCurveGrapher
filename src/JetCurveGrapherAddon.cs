using System.Collections.Generic;
using UnityEngine;

namespace JetCurveGrapher
{
    /// <summary>
    /// Adds a "Thrust curve" button to the PAW of every air-breathing engine, in the editors
    /// and in flight, and owns the graph windows.
    ///
    /// No PartModule and no ModuleManager patch: the button is a BaseEvent added at runtime to
    /// the engine's own event list when the PAW is built (onPartActionUICreate fires inside
    /// UIPartActionWindow.CreatePartList, before it reads the modules' events). Nothing is
    /// written to craft or save files, so removing the mod leaves no trace.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.FlightAndEditor, false)]
    public sealed class JetCurveGrapherAddon : MonoBehaviour
    {
        public const string EventName = "JetCurveGrapher_Toggle";
        const string ShowLabel = "Show thrust curve";
        const string HideLabel = "Hide thrust curve";

        public static JetCurveGrapherAddon Instance { get; private set; }

        readonly Dictionary<int, GraphWindow> windows = new Dictionary<int, GraphWindow>();
        int lastToggleFrame = -1;
        int opened;

        public IEnumerable<GraphWindow> Windows { get { return windows.Values; } }

        void Awake()
        {
            Instance = this;
            GameEvents.onPartActionUICreate.Add(OnPartActionUICreate);
        }

        void OnDestroy()
        {
            GameEvents.onPartActionUICreate.Remove(OnPartActionUICreate);
            foreach (GraphWindow w in new List<GraphWindow>(windows.Values)) w.Close();
            windows.Clear();
            if (Instance == this) Instance = null;
        }

        void OnPartActionUICreate(Part part)
        {
            AddButton(part);
        }

        /// <summary>
        /// The module that carries the button: the MultiModeEngine if there is one (it is always
        /// enabled, while the inactive engine mode may not be), else the first air-breathing engine.
        /// </summary>
        public static PartModule ButtonHost(Part part)
        {
            if (part == null) return null;
            List<ModuleEngines> engines = part.FindModulesImplementing<ModuleEngines>();
            ModuleEngines first = null;
            foreach (ModuleEngines e in engines)
                if (Engines.IsAirBreathing(e)) { first = e; break; }
            if (first == null) return null;
            MultiModeEngine mme = part.FindModuleImplementing<MultiModeEngine>();
            return mme != null ? (PartModule)mme : first;
        }

        /// <summary>Adds the button to this part's engine (idempotent). False if the part has no air-breathing engine.</summary>
        public static bool AddButton(Part part)
        {
            PartModule host = ButtonHost(part);
            if (host == null) return false;
            if (host.Events.Contains(EventName)) return true;

            var attr = new KSPEvent
            {
                guiName = ShowLabel,
                guiActive = true,
                guiActiveEditor = true,
                guiActiveUncommand = true,   // read-only info: no need for a probe connection or crew
                requireFullControl = false,
                active = true,
            };
            Part target = part;
            host.Events.Add(new BaseEvent(host.Events, EventName, () =>
            {
                if (Instance != null) Instance.Toggle(target);
            }, attr));
            return true;
        }

        public bool IsOpen(Part part)
        {
            return part != null && windows.ContainsKey(part.GetInstanceID());
        }

        public GraphWindow WindowFor(Part part)
        {
            GraphWindow w;
            return part != null && windows.TryGetValue(part.GetInstanceID(), out w) ? w : null;
        }

        public void Toggle(Part part)
        {
            // A PAW click is also sent to the part's symmetry counterparts: one window per click.
            if (Time.frameCount == lastToggleFrame) return;
            lastToggleFrame = Time.frameCount;
            if (IsOpen(part)) WindowFor(part).Close();
            else Open(part);
        }

        public GraphWindow Open(Part part)
        {
            if (part == null) return null;
            GraphWindow w = WindowFor(part);
            if (w != null) return w;
            w = new GraphWindow(part);
            windows[part.GetInstanceID()] = w;
            w.Spawn(opened++);
            SetButtonLabel(part, HideLabel);
            return w;
        }

        internal void Forget(GraphWindow w)
        {
            if (w.Part != null)
            {
                windows.Remove(w.Part.GetInstanceID());
                SetButtonLabel(w.Part, ShowLabel);
            }
            else
            {
                int key = 0;
                bool found = false;
                foreach (KeyValuePair<int, GraphWindow> kv in windows)
                    if (kv.Value == w) { key = kv.Key; found = true; break; }
                if (found) windows.Remove(key);
            }
        }

        static void SetButtonLabel(Part part, string label)
        {
            PartModule host = ButtonHost(part);
            if (host == null || !host.Events.Contains(EventName)) return;
            host.Events[EventName].guiName = label;
        }
    }
}
