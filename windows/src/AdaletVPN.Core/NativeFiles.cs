namespace AdaletVPN.Core;

public static class NativeFiles
{
    public static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "native", "win-x64");
    public static string LibraryPath => Path.Combine(DirectoryPath, "libopenconnect-5.dll");
    public static string ScriptPath => Path.Combine(DirectoryPath, "vpnc-script-win.js");
    public static string AkisModulePath => Path.Combine(Environment.SystemDirectory, "akisp11.dll");
    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, "AdaletVPN.Worker.exe");
    public static IReadOnlyList<(string Label, bool Available)> Check() => new[]
    {
        ("OpenConnect 64 bit kütüphanesi", File.Exists(LibraryPath)),
        ("Windows ağ yapılandırma betiği", File.Exists(ScriptPath)),
        ("Wintun sanal ağ sürücüsü", File.Exists(Path.Combine(AppContext.BaseDirectory, "wintun.dll"))),
        ("Bağlantı yardımcısı", File.Exists(WorkerPath)),
        ("AKİS 64 bit kart sürücüsü", File.Exists(AkisModulePath))
    };
    public static bool Ready => File.Exists(LibraryPath) && File.Exists(ScriptPath) && File.Exists(Path.Combine(AppContext.BaseDirectory, "wintun.dll")) &&
        File.Exists(WorkerPath) && File.Exists(AkisModulePath);
}
