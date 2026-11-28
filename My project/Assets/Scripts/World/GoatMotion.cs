using UnityEngine;

namespace Amusnet.World
{
    internal sealed class GoatMotion
    {
        internal enum Pose { Relaxed, Braced, Tugging, Carrying, Escaping }

        private readonly struct Joint
        {
            internal readonly Transform Transform;
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;

            internal Joint(Transform transform)
            {
                Transform = transform;
                Position = transform ? transform.localPosition : Vector3.zero;
                Rotation = transform ? transform.localRotation : Quaternion.identity;
            }
        }

        private readonly Joint body;
        private readonly Joint head;
        private readonly Joint[] legs;
        private readonly Vector3 bodyScale;
        private float clock;
        private float stride;
        private float direction = 1f;
        private float movement;
        private float escape;

        internal GoatMotion(Transform body, Transform head, Transform[] legs)
        {
            this.body = new Joint(body);
            this.head = new Joint(head);
            bodyScale = body ? body.localScale : Vector3.one;
            this.legs = new Joint[legs?.Length ?? 0];
            for (int i = 0; i < this.legs.Length; i++)
                this.legs[i] = new Joint(legs[i]);
        }

        internal void Tick(float deltaTime, float signedTravel, Pose pose, float poseTime)
        {
            if (deltaTime <= 0f)
                return;

            clock += deltaTime;
            float speed = Mathf.Abs(signedTravel) / deltaTime;
            float blend = 1f - Mathf.Exp(-13f * deltaTime);
            movement = Mathf.Lerp(movement, Mathf.Clamp01(speed / 2f), blend);
            escape = Mathf.Lerp(escape, pose == Pose.Escaping ? 1f : 0f, blend);
            if (signedTravel != 0f)
                direction = Mathf.Sign(signedTravel);

            float strideLength = Mathf.Lerp(direction < 0f ? 0.78f : 0.96f, 0.72f, escape);
            stride = Mathf.Repeat(stride + Mathf.Abs(signedTravel) / strideLength, 1f);

            float stanceEnd = Mathf.Lerp(0.64f, 0.53f, escape);
            float legSwing = Mathf.Lerp(direction < 0f ? 13f : 17f, 21f, escape) * direction;
            foreach (Joint leg in legs)
            {
                if (!leg.Transform)
                    continue;

                bool isFront = leg.Position.z > 0f;
                bool isRight = leg.Position.x > 0f;
                // The walk staggers four footfalls. The escape groups diagonal pairs.
                float walkOffset = isFront ? (isRight ? 0.5f : 0f) : (isRight ? 0.24f : 0.74f);
                float trotOffset = isFront == isRight ? 0.5f : 0f;
                float step = Mathf.Repeat(stride + Mathf.Lerp(walkOffset, trotOffset, escape), 1f);
                float swing = Mathf.InverseLerp(stanceEnd, 1f, step);
                float pitch = step < stanceEnd
                    ? Mathf.Lerp(-legSwing, legSwing, step / stanceEnd)
                    : Mathf.SmoothStep(legSwing, -legSwing, swing);
                pitch *= movement;
                float lift = Mathf.Sin(Mathf.PI * swing) * Mathf.Lerp(0.054f, 0.079f, escape) * movement;
                float ankleRise = (1f - Mathf.Cos(pitch * Mathf.Deg2Rad)) * 0.38f;
                leg.Transform.localPosition = Vector3.Lerp(leg.Transform.localPosition,
                    leg.Position + Vector3.up * (lift - ankleRise), blend);
                leg.Transform.localRotation = Quaternion.Slerp(leg.Transform.localRotation,
                    leg.Rotation * Quaternion.Euler(pitch, 0f, 0f), blend);
            }

            float footfall = Mathf.Cos(stride * 4f * Mathf.PI);
            float breath = Mathf.Sin(clock * 2.4f) * (1f - movement);
            if (body.Transform)
            {
                float bob = footfall * Mathf.Lerp(0.005f, 0.010f, escape) * movement;
                body.Transform.localPosition = body.Position + Vector3.up * (bob + breath * 0.003f);
                body.Transform.localRotation = body.Rotation *
                    Quaternion.Euler(footfall * movement * 1.4f, 0f, 0f);
                body.Transform.localScale = Vector3.Scale(bodyScale, new Vector3(1f, 1f + breath * 0.016f, 1f));
            }

            if (head.Transform)
            {
                float pitch = pose switch
                {
                    Pose.Tugging => -12f + Mathf.Cos(poseTime * 20f) * 10f,
                    Pose.Carrying => -12f + footfall * movement * 2f,
                    Pose.Braced => -2f - movement * 2f,
                    Pose.Escaping => -7f + footfall * movement * 4f,
                    _ => -4f + breath * 2f + footfall * movement * 2f
                };
                float yaw = pose == Pose.Relaxed ? Mathf.Sin(clock * 1.2f) * 4f * (1f - movement) : 0f;
                head.Transform.localRotation = Quaternion.Slerp(head.Transform.localRotation,
                    head.Rotation * Quaternion.Euler(pitch, yaw, 0f), blend);
            }
        }
    }
}
