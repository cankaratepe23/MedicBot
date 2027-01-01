using System.Reflection;
using System.Runtime.InteropServices;
using NetCord.Gateway.Voice;

namespace MedicBot.Listener;

/// <summary>
///     Discord encrypts voice from end to end, and NetCord needs Discord's own library for that. There is no NuGet package
///     for it, so it lies next to the speech models: libdave.dll or libdave.so from github.com/discord/libdave, 1.3.0.
/// </summary>
internal static class DaveLibrary
{
    public static void LoadFrom(string folder)
    {
        var path = SpeechRecognizer.ExistingFile(folder, OperatingSystem.IsWindows() ? "libdave.dll" : "libdave.so");
        NativeLibrary.SetDllImportResolver(typeof(VoiceClient).Assembly,
            (string name, Assembly _, DllImportSearchPath? _) => name == "libdave" ? NativeLibrary.Load(path) : IntPtr.Zero);
    }
}
