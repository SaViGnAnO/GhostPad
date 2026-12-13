using GhostPad;
using GhostPad.Core;
using GhostPad.Provider;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

if (args.Contains("--install-driver"))
{
    using var provider = new HidMaestroProvider();
    provider.Install();
    Console.WriteLine("HIDMaestro UMDF2 installation completed. No USB/IP backend was selected.");
    return;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "GhostPad");
builder.Services.AddSingleton<IControllerProvider, HidMaestroProvider>();
builder.Services.AddSingleton<IConfigurationStore>(_ => new JsonConfigurationStore(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GhostPad", "controllers.json")));
builder.Services.AddSingleton<ControllerManager>();
builder.Services.AddHostedService<BrokerService>();
await builder.Build().RunAsync();

internal sealed partial class BrokerService(ControllerManager manager, ILogger<BrokerService> log, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var userSid = config["user-sid"] ?? WindowsIdentity.GetCurrent().User!.Value;
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new(new SecurityIdentifier(userSid), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        log.LogWarning("Experimental provider: abrupt broker-crash neutralization and no-loss rapid transitions are not certified. Input is system-wide.");
        foreach (var c in manager.List().Where(c => c.AutoConnect))
        {
            try { manager.Execute(new(Operation.Connect, c.Id), Guid.Empty); }
            catch (Exception ex) { log.LogError(ex, "Auto-connect failed for {Controller}", c.Id); }
        }
        var clients = new List<Task>();
        var sweep = SweepAsync(stoppingToken);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                clients.RemoveAll(task => task.IsCompletedSuccessfully);
                if (clients.Count >= 16)
                {
                    await Task.WhenAny(clients).WaitAsync(stoppingToken);
                    await Task.WhenAll(clients.Where(task => task.IsCompleted));
                    continue;
                }
                var pipe = NamedPipeServerStreamAcl.Create(Wire.PipeName, PipeDirection.InOut, 16,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, security);
                try { await pipe.WaitForConnectionAsync(stoppingToken); }
                catch { pipe.Dispose(); throw; }
                clients.Add(ServeAsync(pipe, stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            await sweep;
            await Task.WhenAll(clients);
        }
    }

    private async Task SweepAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(token))
                try { manager.Sweep(); }
                catch (Exception ex) { log.LogError(ex, "Writer-loss reset failed"); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        using (pipe)
        {
            var session = Guid.NewGuid();
            try
            {
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out _))
                    throw new IOException("Only local pipe clients are supported.");
                while (pipe.IsConnected && !token.IsCancellationRequested)
                {
                    using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    readTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                    var payload = await Wire.ReadFrameAsync(pipe, readTimeout.Token);
                    var request = Wire.DecodeRequest(payload);
                    Response response;
                    try { response = manager.Execute(request, session); }
                    catch (GhostPadException ex)
                    {
                        log.LogWarning("Request {Operation}: {Code}: {Message}", request.Operation, ex.Code, ex.Message);
                        response = new(ex.Code, ex.Message);
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "Provider/configuration request failed: {Operation}", request.Operation);
                        response = new(ErrorCode.ProviderFailure, ex.Message);
                    }
                    using var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    writeTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                    await Wire.WriteFrameAsync(pipe, Wire.Encode(response), writeTimeout.Token);
                }
            }
            catch (EndOfStreamException) { log.LogDebug("Client disconnected"); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
            { log.LogWarning(ex, "Client transport closed"); }
            finally
            {
                try { manager.ReleaseSession(session); }
                catch (Exception ex) { log.LogError(ex, "Client-loss reset failed"); }
            }
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);
}
