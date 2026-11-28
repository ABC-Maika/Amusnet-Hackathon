using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Amusnet.World
{
    [RequireComponent(typeof(Rigidbody))]
    internal sealed class MutantGoatImpact : MonoBehaviour
    {
        internal void FitToGoat(Renderer[] parts)
        {
            var body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            foreach (Renderer part in parts)
            {
                if (!part || !part.enabled || !part.gameObject.activeInHierarchy)
                    continue;

                Bounds bounds = part.localBounds;
                var hitbox = part.gameObject.AddComponent<BoxCollider>();
                hitbox.center = bounds.center;
                hitbox.size = Vector3.Max(bounds.size * 0.92f, Vector3.one * 0.025f);
                hitbox.isTrigger = true;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            Rigidbody body = other.attachedRigidbody;
            if (other.isTrigger || !body || body.isKinematic || body.transform.IsChildOf(transform) ||
                body.GetComponentInParent<NavMeshAgent>() || body.GetComponentInParent<ButterflyController>() ||
                body.GetComponentInParent<Amusnet.Mess.Destructible>())
                return;

            Throw(body);
        }

        internal void LaunchProp(GameObject prop, Bounds bounds)
        {
            if (!prop.activeInHierarchy)
                return;

            // The village props can be static-batched. Copy their render meshes onto a movable body.
            var flight = new GameObject(prop.name + " (thrown)");
            SceneManager.MoveGameObjectToScene(flight, prop.scene);
            flight.transform.position = bounds.center;
            bool copied = false;
            foreach (MeshRenderer source in prop.GetComponentsInChildren<MeshRenderer>())
            {
                if (!source.enabled || !source.TryGetComponent(out MeshFilter filter) || !filter.sharedMesh)
                    continue;

                var part = new GameObject(source.name);
                part.transform.SetParent(flight.transform);
                part.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                part.transform.localScale = source.transform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                part.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
                copied = true;
            }

            if (!copied)
            {
                Destroy(flight);
                return;
            }

            prop.SetActive(false);
            var collider = flight.AddComponent<BoxCollider>();
            collider.size = Vector3.Max(bounds.size * 0.9f, Vector3.one * 0.15f);
            var body = flight.AddComponent<Rigidbody>();
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Throw(body);
            Destroy(flight, 22f);
        }

        private void Throw(Rigidbody body)
        {
            Vector3 away = Vector3.ProjectOnPlane(body.worldCenterOfMass - transform.position, Vector3.up);
            away = away.sqrMagnitude > 0.01f ? away.normalized : transform.forward;
            body.linearVelocity = away * 24f + Vector3.up * 11f;
            body.angularVelocity = Vector3.Cross(Vector3.up, away) * 5f + Vector3.up * 2f;
        }
    }
}
