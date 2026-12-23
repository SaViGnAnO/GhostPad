namespace GhostPad.Core;

public interface IControllerDevice : IDisposable
{
    void Submit(GamepadState state);
    void SubmitChatPad(ChatPadState state);
    OutputReport[] DrainOutput();
}

public interface IControllerProvider : IDisposable
{
    IControllerDevice Connect(Guid id, bool chatPadEnabled);
}

public sealed record ControllerConfiguration(Guid Id, string Name, bool AutoConnect, bool ChatPadEnabled = false);

public interface IConfigurationStore
{
    ControllerConfiguration[] Load();
    void Save(ControllerConfiguration[] controllers);
}
