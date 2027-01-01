using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

internal static class ServiceSetup
{
    internal const string Name = "MySuccessTally";
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Name,"private");
    static readonly string FileName = Path.Combine(Folder,"connector.bin");
    static readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    static bool active;
    sealed record Pair(int Port,string Key);

    [SupportedOSPlatform("windows")]
    public static void Enroll(IConfiguration config)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Pair(new Uri(config["Tally:Url"]!).Port,config["Erp:ApiKey"]!));
        try
        {
            File.WriteAllBytes(FileName + ".tmp",ProtectedData.Protect(bytes,null,DataProtectionScope.LocalMachine));
            File.Move(FileName + ".tmp",FileName,true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    [SupportedOSPlatform("windows")]
    public static void Load(ConfigurationManager config)
    {
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.LocalMachine);
        try
        {
            var pair = JsonSerializer.Deserialize<Pair>(bytes)!;
            if (pair.Port is < 1 or > 65535 || pair.Key.Length != 64 || !pair.Key.All(Uri.IsHexDigit))
                throw new InvalidDataException("Re-enroll the service.");
            AzureTest.Set(config,pair.Port,pair.Key);
            config["Sync:Directory"] = Path.Combine(Folder,"checkpoints");
            active = true;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public static Task Wait(CancellationToken stop) => active ? Ready.Task.WaitAsync(stop) : Task.CompletedTask;
    public static void Verified() => Ready.TrySetResult();
}

sealed class VerifyService(IConfiguration config, ILogger<VerifyService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await AzureTest.Verify(config["Erp:ApiKey"]!,stop);
                ServiceSetup.Verified();
                return;
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("Service waiting for ERP. {Reason}",AzureTest.Explain(ex));
                await Task.Delay(TimeSpan.FromMinutes(1),stop);
            }
        }
    }
}
