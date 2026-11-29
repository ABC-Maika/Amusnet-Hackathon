using UnityEngine;

namespace Amusnet.ChickenEscape
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class EscapeButterfly : MonoBehaviour
    {
        [SerializeField] Animator wings;
        [SerializeField] Transform model;
        [SerializeField] ParticleSystem gust;

        static readonly int Flapping = Animator.StringToHash("Flapping");
        static readonly int FlightPose = Animator.StringToHash("FlightPose");
        static readonly int LegPose = Animator.StringToHash("FlightLegPose");
        static readonly int FlapRate = Animator.StringToHash("FlightFlapRate");
        CharacterController motor;
        Vector3 motion;
        float speed;
        float takeoff;

        void Awake() => motor = GetComponent<CharacterController>();

        public void Board()
        {
            takeoff = Time.time + .3f;
            wings.Play("Base Layer.Takeoff", 0, 0f);
        }

        public void PerchAt(Vector3 point)
        {
            motion = Vector3.zero;
            speed = 0f;
            Vector3 offset = point - transform.position;
            motor.Move(Vector3.ClampMagnitude(offset, 6f * Time.deltaTime));
            bool landing = offset.sqrMagnitude > .025f;
            wings.SetBool(Flapping, landing);
            wings.SetInteger(FlightPose, landing ? 2 : 0);
        }

        // steer: x turns (A/D), y is throttle (W forward, S brake) - same scheme as the main-game butterfly.
        public void Step(Vector2 steer, float climb, bool controlled, float yardHeight, bool boost = false)
        {
            float floor = yardHeight + .58f;
            if (Physics.Raycast(transform.position + Vector3.up * .28f, Vector3.down, out var ground, 5f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                floor = ground.point.y + .58f;
            float lift = controlled ? climb * 2.85f : Mathf.Clamp((floor - transform.position.y) * 5f, -2.8f, 2.4f);
            float ceiling = yardHeight + 3.65f;
            float height = Mathf.Clamp(transform.position.y + lift * Time.deltaTime, floor - .13f, Mathf.Max(floor, ceiling));
            float cap = boost ? 8.6f : 5.8f;
            if (controlled)
            {
                transform.Rotate(0f, steer.x * 125f * Time.deltaTime, 0f, Space.World);
                float target = Mathf.Max(0f, steer.y) * cap;
                float rate = steer.y < -.01f ? 16f : steer.y > .01f ? 14f : 6f;
                speed = Mathf.MoveTowards(speed, target, rate * Time.deltaTime);
            }
            else speed = Mathf.MoveTowards(speed, 0f, 15f * Time.deltaTime);
            motion = transform.forward * speed;
            motor.Move(motion * Time.deltaTime + Vector3.up * (height - transform.position.y));

            bool flying = controlled || Mathf.Abs(height - floor) > .12f;
            wings.SetBool(Flapping, flying);
            wings.SetInteger(FlightPose, controlled && Time.time < takeoff ? 1 : flying ? 2 : 0);
            wings.SetFloat(LegPose, Mathf.InverseLerp(-2.7f, 2.7f, lift), .12f, Time.deltaTime);
            wings.SetFloat(FlapRate, flying ? 1.13f : .85f, .12f, Time.deltaTime);
            // The model's head points along -Z, so turn it 180 degrees to fly nose-first.
            float bank = controlled ? -steer.x * 22f : 0f;
            model.localRotation = Quaternion.Slerp(model.localRotation, Quaternion.Euler(lift * 8f, 180f, bank),
                1f - Mathf.Exp(-10f * Time.deltaTime));
        }

        public void GustAt(Vector3 point)
        {
            if (!gust) return;
            var direction = point - transform.position;
            if (direction.sqrMagnitude > .01f) gust.transform.rotation = Quaternion.LookRotation(direction);
            gust.Emit(24);
        }
    }
}
