using System.Reflection;
using ClientSimNet;
using NUnit.Framework;

namespace VVBC.Simulation
{
    // Every Ballpark case except the measurements fails when one client's Udon sends exceed
    // VRChat's bandwidth limit over one second or the chronic limit over ten seconds; what each client
    // receives is recorded only (docs/development/clientsim-simulation.md#通信量全-ballpark-ケース共通).
    public partial class BallparkTests
    {
        BandwidthMeter bandwidth;

        protected override void WorldStarted()
        {
            var category = GetType().GetMethod(result.scenario)?.GetCustomAttribute<CategoryAttribute>()?.Name;
            if (category == "Diagnostics") return;
            bandwidth = new BandwidthMeter(NetSim.Instance, () => result.steps.Count);
        }

        protected override string WorldStopping()
        {
            if (bandwidth == null) return null;
            result.bandwidth = bandwidth.Close(result.steps);
            bandwidth = null;
            return result.bandwidth.exceeded ? result.bandwidth.verdict : null;
        }

        internal override string Summary => result?.bandwidth?.verdict;
    }
}
