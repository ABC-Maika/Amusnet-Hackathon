using System;
using System.Collections.Generic;
using Butterfly.Animals;
using Butterfly.Death;
using Butterfly.NPC;
using UnityEngine;
using UnityEngine.UI;

namespace Butterfly.UI
{
    /// <summary>
    /// "Tasks" card on the HUD. Any system can post objectives:
    ///   TaskPanel.Set("laundry", "Drop the laundry in the square", 0, 3);
    ///   TaskPanel.Progress("laundry", 2);   TaskPanel.Complete("laundry");   TaskPanel.Remove("laundry");
    /// Starter tasks (startTasks) can track existing systems automatically (allies, anger tier, hiding, survival).
    /// Finished tasks light up, then leave the list after a short delay.
    /// Built by Death > Add Anger and Predator UI (Editor/DeathHudBuilder.cs).
    /// </summary>
    public class TaskPanel : MonoBehaviour
    {
        public enum Tracker { Manual, RecruitAllies, ReachAngerTier, HideFromPredator, SurviveSeconds }

        [Serializable]
        public class TaskDef
        {
            public string id;
            public string text;
            public Tracker tracker = Tracker.Manual;
            [Min(1)] public int target = 1;
        }

        public static TaskPanel Instance { get; private set; }

        [Header("Layout (set by the builder)")]
        public RectTransform list;
        public GameObject rowTemplate;
        public CanvasGroup group;

        [Header("Starter tasks")]
        public List<TaskDef> startTasks = new List<TaskDef>();
        [Tooltip("Seconds a finished task stays visible before it leaves the list.")]
        public float doneLinger = 4f;

        class Row
        {
            public TaskDef def;
            public GameObject go;
            public Image box, check;
            public Text label, progress;
            public int value;
            public bool done;
            public float doneAt;
            public float flash;
            public string mission;   // "" for the general starter tasks; otherwise the ending the task belongs to
            public int step;         // 1-based order within its ending
            public long touched;     // when it was last posted/advanced, so the newest ending wins
        }

        readonly List<Row> rows = new List<Row>();
        float survived;
        long touchCounter;
        string activeMission = "";
        GameObject titleRow;

        /// <summary>The ending whose tasks are on show ("" while only the general tasks show).</summary>
        public static string ActiveMission => Instance != null ? Instance.activeMission : "";

        /// <summary>1-based step of a task within its ending (0 for general tasks or unknown ids). Pointers use it for their 1, 2, 3.</summary>
        public static int StepNumber(string id)
        {
            var r = Instance != null ? Instance.Find(id) : null;
            return r != null ? r.step : 0;
        }

        // Task ids are "<ending>.<task>" or "<ending>_<task>"; ids without a separator are the general starter tasks.
        static string MissionOf(string id)
        {
            int cut = id.IndexOfAny(new[] { '.', '_' });
            return cut > 0 ? id.Substring(0, cut) : "";
        }

        static string MissionTitle(string mission)
        {
            switch (mission)
            {
                case "goat": return "Goat & Laundry";
                case "orchard": return "Orchard Chase";
                case "campfire": return "Campfire Night";
                default: return mission.Length > 0 ? char.ToUpper(mission[0]) + mission.Substring(1) : "Tasks";
            }
        }

        static readonly Color Cream = new Color(0.96f, 0.92f, 0.82f);
        static readonly Color Muted = new Color(0.62f, 0.66f, 0.56f);
        static readonly Color Amber = new Color(1f, 0.70f, 0.22f);

        void Awake()
        {
            // The map scene may carry its own copy for standalone testing: the game's panel stays the one.
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            if (rowTemplate) rowTemplate.SetActive(false);
            foreach (var d in startTasks) Add(d);
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        // ---------- static API ----------

        public static void Set(string id, string text, int progress = 0, int target = 1)
        {
            if (Instance == null) return;
            var r = Instance.Find(id);
            if (r == null && Amusnet.World.EndingProgress.IsTaskDone(id)) return;
            if (r == null) r = Instance.Add(new TaskDef { id = id, text = text, target = Mathf.Max(1, target) });
            if (r == null) return;
            r.def.text = text;
            r.def.target = Mathf.Max(1, target);
            Instance.Touch(r);
            Instance.SetValue(r, progress);
        }

        public static void Progress(string id, int value)
        {
            var r = Instance != null ? Instance.Find(id) : null;
            if (r == null) return;
            if (value > r.value) { Instance.playerActed = true; Instance.Touch(r); }
            Instance.SetValue(r, value);
        }

        public static void Complete(string id)
        {
            var r = Instance != null ? Instance.Find(id) : null;
            if (r == null) return;
            Instance.playerActed = true;
            Instance.SetValue(r, r.def.target);
        }

        public static void Remove(string id)
        {
            var r = Instance != null ? Instance.Find(id) : null;
            if (r == null) return;
            Destroy(r.go);
            Instance.rows.Remove(r);
        }

        // ---------- internals ----------

        Row Find(string id) => rows.Find(r => r.def.id == id);

        Row Add(TaskDef def)
        {
            if (rowTemplate == null || list == null) return null;
            var go = Instantiate(rowTemplate, list);
            go.name = "Task_" + def.id;
            go.SetActive(true);
            var r = new Row
            {
                def = new TaskDef { id = def.id, text = def.text, tracker = def.tracker, target = Mathf.Max(1, def.target) },
                go = go,
                box = go.transform.Find("Box")?.GetComponent<Image>(),
                check = go.transform.Find("Box/Check")?.GetComponent<Image>(),
                label = go.transform.Find("Label")?.GetComponent<Text>(),
                progress = go.transform.Find("Progress")?.GetComponent<Text>(),
            };
            r.mission = MissionOf(def.id);
            r.step = r.mission.Length == 0 ? 0 : 1 + rows.FindAll(o => o.mission == r.mission).Count;
            rows.Add(r);
            Touch(r);
            Refresh(r);
            return r;
        }

        // Starting or advancing a task of an ending makes that ending the one on show.
        // Until the player advances any task, the earthquake (orchard) mission stays on show as the first mission,
        // even when other endings post their tasks after it.
        const string FirstMission = "orchard";
        bool playerActed;

        void Touch(Row r)
        {
            r.touched = ++touchCounter;
            if (r.mission.Length == 0) return;
            if (!playerActed && activeMission == FirstMission && r.mission != FirstMission) return;
            activeMission = r.mission;
        }

        // Shows only the active ending's tasks (or the general ones while no ending is under way) plus an ending title row.
        void ApplyMission()
        {
            if (activeMission.Length > 0 && !rows.Exists(r => r.mission == activeMission))
            {
                // That ending has no tasks left: fall back to the most recently touched ending that still has some.
                activeMission = "";
                long best = -1;
                foreach (var r in rows)
                    if (r.mission.Length > 0 && r.touched > best) { best = r.touched; activeMission = r.mission; }
            }
            foreach (var r in rows)
            {
                bool show = r.mission == activeMission;
                if (r.go && r.go.activeSelf != show) r.go.SetActive(show);
            }
            UpdateTitle();
        }

        void UpdateTitle()
        {
            bool want = activeMission.Length > 0 && rowTemplate && list;
            if (want && !titleRow)
            {
                titleRow = Instantiate(rowTemplate, list);
                titleRow.name = "Mission_Title";
                foreach (var img in titleRow.GetComponentsInChildren<Image>(true)) img.enabled = false;
                var p = titleRow.transform.Find("Progress")?.GetComponent<Text>();
                if (p) p.text = "";
            }
            if (!titleRow) return;
            titleRow.SetActive(want);
            if (!want) return;
            titleRow.transform.SetAsFirstSibling();
            var label = titleRow.transform.Find("Label")?.GetComponent<Text>();
            if (label) { label.text = MissionTitle(activeMission).ToUpperInvariant(); label.color = Amber; label.fontStyle = FontStyle.Bold; }
        }

        void SetValue(Row r, int value)
        {
            if (r.done) return;
            r.value = Mathf.Clamp(value, 0, r.def.target);
            if (r.value >= r.def.target)
            {
                r.done = true;
                if (r.mission.Length > 0) Amusnet.World.EndingProgress.MarkTaskDone(r.def.id);
                r.doneAt = Time.unscaledTime;
                Amusnet.Audio.AudioManager.PlayFlat(Amusnet.Audio.SoundCue.TaskDone, .45f);
                r.flash = 1f;
            }
            Refresh(r);
        }

        void Refresh(Row r)
        {
            if (r.label)
            {
                r.label.text = r.step > 0 ? $"{r.step}. {r.def.text}" : r.def.text;
                r.label.color = r.done ? Muted : Cream;
            }
            if (r.progress)
            {
                r.progress.text = r.def.target > 1 ? $"{r.value}/{r.def.target}" : r.done ? "done" : "";
                r.progress.color = r.done ? Muted : Amber;
            }
            if (r.check) r.check.enabled = r.done;
        }

        void Update()
        {
            if (GameFlow.Instance != null && GameFlow.Instance.ActivityActive)
            {
                if (group) group.alpha = 0f;
                return;
            }
            if (PauseMenu.IsPaused) return;
            if (GameFlow.Instance == null || GameFlow.Instance.IsRunning) survived += Time.deltaTime; // not on the menu, death cam or win cinematic

            foreach (var r in rows.ToArray())
            {
                if (!r.done) Track(r);

                if (r.flash > 0f)
                {
                    r.flash = Mathf.Max(0f, r.flash - Time.unscaledDeltaTime * 1.5f);
                    if (r.box) r.box.transform.localScale = Vector3.one * (1f + 0.35f * r.flash);
                }
                if (r.done && Time.unscaledTime - r.doneAt > doneLinger)
                {
                    var cg = r.go.GetComponent<CanvasGroup>();
                    if (cg == null) cg = r.go.AddComponent<CanvasGroup>();
                    cg.alpha = Mathf.MoveTowards(cg.alpha, 0f, Time.unscaledDeltaTime * 2f);
                    if (cg.alpha <= 0f) { Destroy(r.go); rows.Remove(r); }
                }
            }

            ApplyMission();
            if (group) group.alpha = Mathf.MoveTowards(group.alpha, rows.Exists(r => r.mission == activeMission) ? 1f : 0f, Time.unscaledDeltaTime * 3f);
        }

        void Track(Row r)
        {
            switch (r.def.tracker)
            {
                case Tracker.RecruitAllies:
                    SetValue(r, RebelAnimal.Allies.Count);
                    break;
                case Tracker.ReachAngerTier:
                    if (AngerLevels.Instance != null) SetValue(r, (int)AngerLevels.Instance.Tier);
                    break;
                case Tracker.HideFromPredator:
                    if (PredatorMeter.Instance != null && PredatorMeter.Instance.IsHidden) SetValue(r, r.def.target);
                    break;
                case Tracker.SurviveSeconds:
                    SetValue(r, Mathf.FloorToInt(survived));
                    break;
            }
        }
    }
}
