using System.Runtime.InteropServices;

namespace Tellie.Playback;

/// <summary>
/// The questions LibVLC asks, which for Tellie is one: whether to go on with a certificate nobody signed. Set directly rather than
/// through LibVLCSharp, whose SetDialogHandlers passes the table of callbacks itself where LibVLC expects its address. Windows
/// happens to pass a structure that size by address; Linux copies it onto the stack, so LibVLC read junk, and the first stream
/// it could not open ended the whole program.
/// </summary>
internal static class VlcDialogs
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Callbacks
    {
        public IntPtr DisplayError, DisplayLogin, DisplayQuestion, DisplayProgress, Cancel, UpdateProgress;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Error(IntPtr data, IntPtr title, IntPtr text);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Login(IntPtr data, IntPtr id, IntPtr title, IntPtr text, IntPtr user, byte askStore);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Question(IntPtr data, IntPtr id, IntPtr title, IntPtr text, int type, IntPtr cancel, IntPtr first, IntPtr second);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Progress(IntPtr data, IntPtr id, IntPtr title, IntPtr text, byte indeterminate, float position, IntPtr cancel);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Cancelled(IntPtr data, IntPtr id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Updated(IntPtr data, IntPtr id, float position, IntPtr text);

    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_dialog_set_callbacks(IntPtr instance, ref Callbacks callbacks, IntPtr data);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)] private static extern int libvlc_dialog_post_action(IntPtr id, int action);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)] private static extern int libvlc_dialog_dismiss(IntPtr id);

    // Kept for as long as the program runs: LibVLC calls them from its own threads.
    private static readonly Error OnError = (_, _, _) => { };
    private static readonly Login OnLogin = (_, id, _, _, _, _) => libvlc_dialog_dismiss(id);
    private static readonly Question OnQuestion = Answer;
    private static readonly Progress OnProgress = (_, _, _, _, _, _, _) => { };
    private static readonly Cancelled OnCancel = (_, id) => libvlc_dialog_dismiss(id);
    private static readonly Updated OnUpdate = (_, _, _, _) => { };

    /// <summary>
    /// Sets the callbacks for one engine. LibVLC asks "View certificate", then "Accept 24 hours": both are the first answer,
    /// given only while <paramref name="allow"/> says so; anything else is turned down. Dispose the result after the engine.
    /// </summary>
    public static IDisposable Answer(IntPtr instance, Func<bool> allow)
    {
        var data = GCHandle.Alloc(allow);
        var callbacks = new Callbacks
        {
            DisplayError = Marshal.GetFunctionPointerForDelegate(OnError),
            DisplayLogin = Marshal.GetFunctionPointerForDelegate(OnLogin),
            DisplayQuestion = Marshal.GetFunctionPointerForDelegate(OnQuestion),
            DisplayProgress = Marshal.GetFunctionPointerForDelegate(OnProgress),
            Cancel = Marshal.GetFunctionPointerForDelegate(OnCancel),
            UpdateProgress = Marshal.GetFunctionPointerForDelegate(OnUpdate),
        };
        libvlc_dialog_set_callbacks(instance, ref callbacks, GCHandle.ToIntPtr(data)); // LibVLC copies the table
        return new Release(data);
    }

    private static void Answer(IntPtr data, IntPtr id, IntPtr title, IntPtr text, int type, IntPtr cancel, IntPtr first, IntPtr second)
    {
        var yes = false;
        // An error must not escape into LibVLC: it would end the program.
        try { yes = GCHandle.FromIntPtr(data).Target is Func<bool> allow && allow(); }
        catch { }
        if (yes) libvlc_dialog_post_action(id, 1); else libvlc_dialog_dismiss(id);
    }

    private sealed class Release(GCHandle data) : IDisposable
    {
        public void Dispose() { if (data.IsAllocated) data.Free(); }
    }
}
