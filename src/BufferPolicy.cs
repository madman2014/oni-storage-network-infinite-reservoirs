using System;

namespace ReservoirIntegration
{
    // Pure sizing policy. Does not change the installed v0.1.1 or allocate game objects.
    // Rates are per simulated second, not real wall time.
    public struct BufferPlan
    {
        public readonly float CapacityKg;
        public readonly float TargetKg;
        public readonly bool NeedsOnDemand;
        public readonly double OutputBurstKg;
        public readonly double InputBurstKg;

        internal BufferPlan(float capacity, float target, bool needsOnDemand,
            double outputBurst, double inputBurst)
        {
            CapacityKg = capacity; TargetKg = target; NeedsOnDemand = needsOnDemand;
            OutputBurstKg = outputBurst; InputBurstKg = inputBurst;
        }
    }

    public static class BufferPolicy
    {
        public const int DefaultPortBudget = 32;
        public const float MinCapacityKg = 8192f;
        // Keep the physical float inventory bounded. Never store the entire virtual reserve in it.
        public const float MaxCapacityKg = 16384f;

        public static BufferPlan Calculate(bool liquid, int inputPorts, int outputPorts,
            double maxOutputRate, double portCapacityMultiplier, double refillSeconds)
        {
            if (inputPorts < 0 || outputPorts < 0 ||
                !Positive(maxOutputRate) || !Positive(portCapacityMultiplier) ||
                !Positive(refillSeconds)) throw new ArgumentOutOfRangeException();
            double pipeRate = liquid ? 10.0 : 1.0;
            // Full input caches can flush in one update. Include one direct pipe.
            double ingress = inputPorts * 200.0 * portCapacityMultiplier + pipeRate * refillSeconds;
            // For a refill interval of up to 1 second, budget a whole network request wave.
            // Longer intervals need one extra wave for phase alignment.
            double waves = Math.Max(1.0, Math.Ceiling(refillSeconds));
            ingress *= waves;
            double egress = outputPorts * maxOutputRate * waves + pipeRate * refillSeconds;
            double desiredTarget = Math.Max(liquid ? 1024.0 : 256.0, Math.Ceiling(1.25 * egress));
            double desiredFree = Math.Ceiling(1.10 * ingress);
            double required = desiredTarget + desiredFree;
            bool needsOnDemand = required > MaxCapacityKg;
            float cap = MinCapacityKg;
            while (cap < required && cap < MaxCapacityKg) cap *= 2f;
            // If configured aggregate demand is enormous, don't increase float mass indefinitely.
            // The caller must service requests on demand or explicitly backpressure them.
            float target = (float)Math.Min(desiredTarget, cap * 0.5);
            if (target < egress || cap - target < ingress) needsOnDemand = true;
            return new BufferPlan(cap, target, needsOnDemand, egress, ingress);
        }

        private static bool Positive(double x)
        {
            return x > 0 && !Double.IsNaN(x) && !Double.IsInfinity(x);
        }
    }
}
