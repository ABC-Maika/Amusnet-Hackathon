using System.Collections.Generic;
using UnityEngine;

namespace Amusnet.World
{
    public sealed class ShelterState : MonoBehaviour
    {
        private readonly HashSet<(HidingSpot spot, Collider body)> contacts = new();
        public bool IsHidden
        {
            get
            {
                contacts.RemoveWhere(c => !c.spot || !c.spot.isActiveAndEnabled || !c.body || !c.body.enabled || !c.spot.StillOverlaps(c.body));
                return contacts.Count != 0;
            }
        }
        public void Enter(HidingSpot spot, Collider body)
        {
            if (contacts.Add((spot, body)) && contacts.Count == 1) Amusnet.Audio.AudioManager.PlayFlat(Amusnet.Audio.SoundCue.Hide, .32f);
        }

        public void Leave(HidingSpot spot, Collider body)
        {
            if (contacts.Remove((spot, body)) && contacts.Count == 0) Amusnet.Audio.AudioManager.PlayFlat(Amusnet.Audio.SoundCue.Hide, .22f, 1.25f);
        }
        void OnDisable() => contacts.Clear();
    }
}
