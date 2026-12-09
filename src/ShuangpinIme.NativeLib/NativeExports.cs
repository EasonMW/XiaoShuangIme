using System.Runtime.InteropServices;
using System.Text.Json;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;

namespace ShuangpinIme.NativeLib;

internal sealed class NativeSessionHolder
{
    public LexiconStore Lexicon { get; }
    public List<ShuangpinScheme> Schemes { get; }
    public ImeEngine Engine { get; }
    public string? UserDictPath { get; }

    public NativeSessionHolder(string? dictsDir, string? schemesDir, string? userDictPath)
    {
        Lexicon = new LexiconStore();
        if (!string.IsNullOrWhiteSpace(dictsDir))
            Lexicon.LoadDirectory(dictsDir);
        if (!string.IsNullOrWhiteSpace(userDictPath))
            Lexicon.LoadUserDict(userDictPath);

        UserDictPath = userDictPath;
        Schemes = !string.IsNullOrWhiteSpace(schemesDir)
            ? SchemeCatalog.LoadAll(schemesDir)
            : SchemeCatalog.GetBuiltIns();

        Engine = new ImeEngine(Lexicon, Schemes[0]);
    }
}

public static unsafe class NativeExports
{
    [UnmanagedCallersOnly(EntryPoint = "spime_create")]
    public static nint Create(byte* dictsDirUtf8, byte* schemesDirUtf8, byte* userDictPathUtf8)
    {
        try
        {
            string? dictsDir = Marshal.PtrToStringUTF8((nint)dictsDirUtf8);
            string? schemesDir = Marshal.PtrToStringUTF8((nint)schemesDirUtf8);
            string? userDictPath = Marshal.PtrToStringUTF8((nint)userDictPathUtf8);
            var holder = new NativeSessionHolder(dictsDir, schemesDir, userDictPath);
            return GCHandle.ToIntPtr(GCHandle.Alloc(holder));
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_destroy")]
    public static void Destroy(nint handle)
    {
        if (handle == 0) return;
        var gc = GCHandle.FromIntPtr(handle);
        if (gc.Target is NativeSessionHolder holder && !string.IsNullOrWhiteSpace(holder.UserDictPath))
            holder.Lexicon.SaveUserDict(holder.UserDictPath);
        gc.Free();
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_set_scheme")]
    public static int SetScheme(nint handle, byte* schemeIdUtf8)
    {
        if (GetHolder(handle) is not { } h) return 0;
        string? id = Marshal.PtrToStringUTF8((nint)schemeIdUtf8);
        if (string.IsNullOrWhiteSpace(id)) return 0;
        var found = h.Schemes.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (found is null) return 0;
        h.Engine.ActiveScheme = found;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_set_input_mode")]
    public static void SetInputMode(nint handle, int mode)
    {
        if (GetHolder(handle) is not { } h) return;
        if (mode >= 0 && mode <= 3)
            h.Engine.InputMode = (InputMode)mode;
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_load_dict")]
    public static int LoadDict(nint handle, byte* filePathUtf8)
    {
        if (GetHolder(handle) is not { } h) return -1;
        string? path = Marshal.PtrToStringUTF8((nint)filePathUtf8);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return -1;
        try
        {
            return h.Lexicon.LoadExternalDictionary(path);
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_process_char")]
    public static void ProcessChar(nint handle, byte asciiChar)
    {
        if (GetHolder(handle) is not { } h) return;
        h.Engine.ProcessChar((char)asciiChar);
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_backspace")]
    public static int Backspace(nint handle)
    {
        if (GetHolder(handle) is not { } h) return 0;
        return h.Engine.Backspace() ? 1 : 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_next_page")]
    public static int NextPage(nint handle)
    {
        if (GetHolder(handle) is not { } h) return 0;
        return h.Engine.NextPage() ? 1 : 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_prev_page")]
    public static int PrevPage(nint handle)
    {
        if (GetHolder(handle) is not { } h) return 0;
        return h.Engine.PrevPage() ? 1 : 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_clear")]
    public static void Clear(nint handle)
    {
        if (GetHolder(handle) is not { } h) return;
        h.Engine.Clear();
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_select_candidate")]
    public static byte* SelectCandidate(nint handle, int indexOnPage)
    {
        if (GetHolder(handle) is not { } h) return null;
        string? committed = h.Engine.SelectCandidate(indexOnPage);
        return committed is null ? null : (byte*)Marshal.StringToCoTaskMemUTF8(committed);
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_get_state_json")]
    public static byte* GetStateJson(nint handle)
    {
        if (GetHolder(handle) is not { } h) return null;
        var state = h.Engine.GetViewState();
        string json = JsonSerializer.Serialize(state, CoreJsonContext.Default.ImeViewState);
        return (byte*)Marshal.StringToCoTaskMemUTF8(json);
    }

    [UnmanagedCallersOnly(EntryPoint = "spime_free_string")]
    public static void FreeString(byte* ptr)
    {
        if (ptr != null)
            Marshal.ZeroFreeCoTaskMemUTF8((nint)ptr);
    }

    private static NativeSessionHolder? GetHolder(nint handle)
    {
        if (handle == 0) return null;
        return GCHandle.FromIntPtr(handle).Target as NativeSessionHolder;
    }
}
