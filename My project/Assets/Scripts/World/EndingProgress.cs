using UnityEngine;

namespace Amusnet.World
{
    /// <summary>
    /// Remembers which endings the player has already finished (stored in PlayerPrefs, so it survives restarts).
    /// A finished ending stays marked as done and its scenario will not trigger again.
    /// </summary>
    public static class EndingProgress
    {
        public const string Tsunami = "tsunami", Meteor = "meteor", Fire = "fire", Earthquake = "earthquake",
            Goat = "goat", Chickens = "chickens";

        static string Key(string id) => "ending.done." + id;

        public static bool IsDone(string id) => PlayerPrefs.GetInt(Key(id), 0) == 1;

        public static void MarkDone(string id)
        {
            if (IsDone(id)) return;
            PlayerPrefs.SetInt(Key(id), 1);
            PlayerPrefs.Save();
        }

        const string TasksKey = "ending.tasks.done";

        public static bool IsTaskDone(string id) => (";" + PlayerPrefs.GetString(TasksKey, "") + ";").Contains(";" + id + ";");

        public static void MarkTaskDone(string id)
        {
            if (IsTaskDone(id)) return;
            string s = PlayerPrefs.GetString(TasksKey, "");
            PlayerPrefs.SetString(TasksKey, s.Length == 0 ? id : s + ";" + id);
            PlayerPrefs.Save();
        }

        /// <summary>Tsunami needs the four small endings first; the meteor is the grand finale after everything else.</summary>
        public static bool Unlocked(string id)
        {
            bool small = IsDone(Fire) && IsDone(Earthquake) && IsDone(Goat) && IsDone(Chickens);
            if (id == Tsunami) return small;
            if (id == Meteor) return small && IsDone(Tsunami);
            return true;
        }

        public static void ResetAll()
        {
            PlayerPrefs.DeleteKey(TasksKey);
            foreach (var id in new[] { Tsunami, Meteor, Fire, Earthquake, Goat, Chickens })
                PlayerPrefs.DeleteKey(Key(id));
            PlayerPrefs.Save();
        }
    }
}
