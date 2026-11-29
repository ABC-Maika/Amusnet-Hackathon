using System.Collections.Generic;
using UnityEngine;

namespace Amusnet.World
{
    /// <summary>
    /// Remembers which endings the player has finished in the current run. A finished ending stays done and
    /// its scenario will not trigger again, also after a death (the run continues in the same scene).
    /// Kept in memory only: quitting to the menu, restarting or closing the game starts over (GameFlow clears it).
    /// </summary>
    public static class EndingProgress
    {
        public const string Tsunami = "tsunami", Meteor = "meteor", Fire = "fire", Earthquake = "earthquake",
            Goat = "goat", Chickens = "chickens";

        static readonly HashSet<string> done = new();
        static readonly HashSet<string> tasksDone = new();

        // Domain reload is off in this project: start each Play Mode session empty.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { done.Clear(); tasksDone.Clear(); }

        public static bool IsDone(string id) => done.Contains(id);

        public static void MarkDone(string id) => done.Add(id);

        public static bool IsTaskDone(string id) => tasksDone.Contains(id);

        public static void MarkTaskDone(string id) => tasksDone.Add(id);

        /// <summary>Tsunami needs the four small endings first; the meteor is the grand finale after everything else.</summary>
        public static bool Unlocked(string id)
        {
            bool small = IsDone(Fire) && IsDone(Earthquake) && IsDone(Goat) && IsDone(Chickens);
            if (id == Tsunami) return small;
            if (id == Meteor) return small && IsDone(Tsunami);
            return true;
        }

        public static void ResetAll() { done.Clear(); tasksDone.Clear(); }
    }
}
