using UnityEngine;

namespace Amusnet.World
{
    internal sealed class GoatMotion
    {
        internal enum Pose { Relaxed, Braced, Tugging, Carrying, Escaping, HouseImpact, Chewing }

        private readonly struct Joint
        {
            internal readonly Transform Transform;
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;
            internal readonly Vector3 Scale;

            internal Joint(Transform transform)
            {
                Transform = transform;
                Position = transform ? transform.localPosition : Vector3.zero;
                Rotation = transform ? transform.localRotation : Quaternion.identity;
                Scale = transform ? transform.localScale : Vector3.one;
            }

            internal void Apply()
            {
                if (!Transform) return;
                Transform.SetLocalPositionAndRotation(Position, Rotation);
                Transform.localScale = Scale;
            }
        }

        private readonly Joint body;
        private readonly Joint head;
        private readonly Joint[] legs;
        private readonly Vector3 bodyScale;
        private readonly Joint[] savedLegs;
        private Joint savedBody;
        private Joint savedHead;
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
            savedLegs = new Joint[this.legs.Length];
            for (int i = 0; i < this.legs.Length; i++)
                this.legs[i] = new Joint(legs[i]);
        }

        internal void SavePose()
        {
            savedBody = new Joint(body.Transform);
            savedHead = new Joint(head.Transform);
            for (int i = 0; i < legs.Length; i++)
                savedLegs[i] = new Joint(legs[i].Transform);
        }

        internal void RestorePose()
        {
            savedBody.Apply();
            savedHead.Apply();
            foreach (Joint leg in savedLegs)
                leg.Apply();
        }

        internal int Tick(float deltaTime, float signedTravel, Pose pose, float poseTime, bool mutant = false)
        {
            if (deltaTime <= 0f)
                return 0;

            clock += deltaTime;
            float speed = Mathf.Abs(signedTravel) / deltaTime;
            float blend = 1f - Mathf.Exp(-13f * deltaTime);
            movement = Mathf.Lerp(movement, Mathf.Clamp01(speed / 2f), blend);
            escape = Mathf.Lerp(escape, pose == Pose.Escaping ? 1f : 0f, blend);
            if (signedTravel != 0f)
                direction = Mathf.Sign(signedTravel);

            float strideLength = Mathf.Lerp(direction < 0f ? 0.78f : 0.96f, 0.72f, escape);
            if (mutant)
                strideLength *= 6f;
            float previousStride = stride;
            float nextStride = stride + Mathf.Abs(signedTravel) / strideLength;
            stride = Mathf.Repeat(nextStride, 1f);
            int planted = 0;

            float stanceEnd = Mathf.Lerp(0.64f, 0.53f, escape);
            float legSwing = Mathf.Lerp(direction < 0f ? 13f : 17f, 21f, escape) * direction;
            for (int i = 0; i < legs.Length; i++)
            {
                Joint leg = legs[i];
                if (!leg.Transform)
                    continue;

                bool isFront = leg.Position.z > 0f;
                bool isRight = leg.Position.x > 0f;
                // The walk staggers four footfalls. The escape groups diagonal pairs.
                float walkOffset = isFront ? (isRight ? 0.5f : 0f) : (isRight ? 0.24f : 0.74f);
                float trotOffset = isFront == isRight ? 0.5f : 0f;
                float stepOffset = Mathf.Lerp(walkOffset, trotOffset, escape);
                if (Mathf.FloorToInt(previousStride + stepOffset) != Mathf.FloorToInt(nextStride + stepOffset))
                    planted |= 1 << i;
                float step = Mathf.Repeat(stride + stepOffset, 1f);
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
            float hit = pose == Pose.HouseImpact
                ? (poseTime < 0.42f ? Mathf.SmoothStep(0f, 1f, poseTime / 0.42f)
                    : 1f - Mathf.SmoothStep(0f, 1f, (poseTime - 0.42f) / 0.48f))
                : 0f;
            if (body.Transform)
            {
                float bob = footfall * Mathf.Lerp(0.005f, 0.010f, escape) * movement;
                body.Transform.localPosition = body.Position + Vector3.up * (bob + breath * 0.003f) + Vector3.forward * (hit * 0.18f);
                body.Transform.localRotation = body.Rotation *
                    Quaternion.Euler(footfall * movement * 1.4f + hit * 12f, 0f, 0f);
                body.Transform.localScale = Vector3.Scale(bodyScale, new Vector3(1f, 1f + breath * 0.016f, 1f));
            }

            if (head.Transform)
            {
                float pitch = pose switch
                {
                    Pose.HouseImpact => poseTime < 0.29f
                        ? Mathf.Lerp(-4f, -27f, poseTime / 0.29f)
                        : Mathf.Lerp(-27f, 33f, Mathf.Clamp01((poseTime - 0.29f) / 0.13f)) * hit,
                    Pose.Chewing => -9f + Mathf.Sin(poseTime * 29f) * 9f,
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
            return planted;
        }
    }
}
