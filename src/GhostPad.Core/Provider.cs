namespace GhostPad.Core;

public interface IControllerDevice : IDisposable
{
    void Submit(GamepadState state);
    OutputReport[] DrainOutput();
}

public interface IControllerProvider : IDisposable
{
    IControllerDevice Connect(Guid id);
}

public sealed record ControllerConfiguration(Guid Id, string Name, bool AutoConnect);

public interface IConfigurationStore
{
    ControllerConfiguration[] Load();
    void Save(ControllerConfiguration[] controllers);
}
