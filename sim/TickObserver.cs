namespace Warhost.Sim
{
    /// <summary>The steps of a tick, in the order they run.</summary>
    public enum TickPhase
    {
        Commands = 0,
        Grid = 1,
        Regiments = 2,
        Steering = 3,
        Combat = 4,
        Integrate = 5,
        Economy = 6,
        Hash = 7,
    }

    /// <summary>
    /// Something outside the sim that wants to know when each step of a tick finishes,
    /// typically to time it. Must not change the simulation.
    /// </summary>
    public interface ITickObserver
    {
        void PhaseDone(TickPhase phase);
    }
}
