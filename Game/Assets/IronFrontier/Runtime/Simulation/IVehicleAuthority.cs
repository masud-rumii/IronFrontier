namespace IronFrontier.Simulation
{
    /// <summary>
    /// Thin authority boundary separating input submission from presentation state.
    /// Implemented by LocalVehicleAuthority (offline) and NetworkVehicleAuthority (NGO server/client).
    /// </summary>
    public interface IVehicleAuthority
    {
        bool IsAuthoritative { get; }
        VehicleStateSnapshot CurrentState { get; }
        void SubmitCommand(in VehicleCommand command);
    }
}
