using UnityEngine;

namespace Amusnet.World
{
    public sealed class BreakableHouseSupport : MonoBehaviour
    {
        [SerializeField] private RollingTimberPreview timber;
        [SerializeField] private Transform intactHouse;
        [SerializeField] private GameObject[] breakawayPieces;
        [SerializeField, Min(0f)] private float minimumHitSpeed = 2f;

        public bool Collapsed { get; private set; }

        private void OnCollisionEnter(Collision collision)
        {
            var log = collision.rigidbody;
            if (Collapsed || !timber.Released || !log || !log.transform.IsChildOf(timber.transform) ||
                collision.relativeVelocity.sqrMagnitude < minimumHitSpeed * minimumHitSpeed)
                return;

            Collapsed = true;
            Vector3 push = Vector3.ProjectOnPlane(collision.relativeVelocity, Vector3.up);
            if (Vector3.Dot(push, transform.position - log.worldCenterOfMass) < 0f)
                push = -push;

            var debris = new GameObject("Collapsed Cottage");
            debris.transform.SetParent(intactHouse.parent, false);
            foreach (GameObject piece in breakawayPieces)
            {
                GameObject fragment = Instantiate(piece, piece.transform.position, piece.transform.rotation, debris.transform);
                fragment.GetComponent<Collider>().enabled = true;
                var body = fragment.AddComponent<Rigidbody>();
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                body.AddForce(push * 0.45f, ForceMode.VelocityChange);
            }
            intactHouse.gameObject.SetActive(false);
        }
    }
}
