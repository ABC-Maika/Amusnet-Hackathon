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

        public static void ResetAll()
        {
            foreach (var id in new[] { Tsunami, Meteor, Fire, Earthquake, Goat, Chickens })
                PlayerPrefs.DeleteKey(Key(id));
            PlayerPrefs.Save();
        }
    }
}
