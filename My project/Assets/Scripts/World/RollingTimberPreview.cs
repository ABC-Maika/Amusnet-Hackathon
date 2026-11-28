using Amusnet.Audio;
using UnityEngine;

namespace Amusnet.World
{
    public sealed class RollingTimberPreview : MonoBehaviour
    {
        [SerializeField] private Transform backUpPoint;
        [SerializeField] private BoxCollider impactZone;
        [SerializeField] private Rigidbody[] logs;
        [SerializeField] private Transform houseSupportTarget;
        [SerializeField, Min(0f)] private float houseLaunchSpeed = 4f;

        public Transform BackUpPoint => backUpPoint;
        public bool Released { get; private set; }

        public bool TryRelease(Vector3 contact)
        {
            if (Released || !impactZone.bounds.Contains(contact))
                return false;

            Released = true;
            AudioManager.Play(SoundCue.Branch, contact, .55f, .86f, 30f);
            foreach (Rigidbody log in logs)
            {
                log.isKinematic = false;
                Vector3 launch = -transform.right * 1.3f;
                if (houseSupportTarget)
                {
                    Vector3 direction = houseSupportTarget.position - log.worldCenterOfMass;
                    direction.y = 0f;
                    launch = direction.normalized * houseLaunchSpeed;
                }
                log.AddForce(launch, ForceMode.VelocityChange);
            }
            return true;
        }

        private void OnGUI()
        {
            // Preview-scene hints only: the real game (which has a GameFlow) shows none.
            if (!Released || (GetComponentInParent<GoatLaundryPreview>() is GoatLaundryPreview laundry && !laundry.ShowPreviewHints)) return;
            var mutantGoat = MutantGoatQuest.GetActive(gameObject.scene);
            if (GameFlow.Instance != null || (mutantGoat && mutantGoat.IsShowingCinematic)) return;
            GUI.Box(new Rect(16, 94, Mathf.Min(460, Screen.width - 32), 28), "The goat knocked the timber loose!");
        }
    }
}
