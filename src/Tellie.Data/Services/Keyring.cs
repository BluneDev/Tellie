using System.Runtime.InteropServices;

namespace Tellie.Data.Services;

/// <summary>A place the desktop keeps small secrets, locked with the person's log in.</summary>
public interface IKeyring
{
    /// <summary>Null when there is none under this name, or the keyring cannot be reached or stays locked.</summary>
    string? Load(string name);

    /// <summary>False when it could not be saved.</summary>
    bool Save(string name, string secret);
}

/// <summary>GNOME Keyring, KWallet and the others that speak the Secret Service, through libsecret.</summary>
public sealed class SecretServiceKeyring : IKeyring
{
    private const string Secret = "libsecret-1.so.0", Glib = "libglib-2.0.so.0", Gio = "libgio-2.0.so.0", GObject = "libgobject-2.0.so.0";

    /// <summary>Long enough to type a keyring password; a prompt that never appears must not leave Tellie waiting for ever.</summary>
    private readonly TimeSpan _wait;
    public SecretServiceKeyring(TimeSpan? wait = null) => _wait = wait ?? TimeSpan.FromSeconds(60);

    /// <summary>Why the keyring could not be used, the last time it could not.</summary>
    public string? LastError { get; private set; }
    private const string SchemaName = "tv.tellie.Key", Attribute = "file";

    public string? Load(string name) => With(name, (schema, attributes, cancel) =>
    {
        var found = secret_password_lookupv_sync(schema, attributes, cancel, out var error);
        Free(error);
        if (found == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(found); }
        finally { secret_password_free(found); }
    });

    public bool Save(string name, string secret) => With(name, (schema, attributes, cancel) =>
    {
        var ok = secret_password_storev_sync(schema, attributes, IntPtr.Zero, "Tellie: the key to the saved logins", secret, cancel, out var error);
        Free(error);
        return ok != 0 ? "saved" : null;
    }) != null;

    private string? With(string name, Func<IntPtr, IntPtr, IntPtr, string?> call)
    {
        if (!OperatingSystem.IsLinux()) return null;
        IntPtr schema = IntPtr.Zero, types = IntPtr.Zero, attributes = IntPtr.Zero, key = IntPtr.Zero, value = IntPtr.Zero;
        try
        {
            var glib = NativeLibrary.Load(Glib);
            IntPtr Table() => g_hash_table_new(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
            key = Marshal.StringToCoTaskMemUTF8(Attribute);
            value = Marshal.StringToCoTaskMemUTF8(name);
            types = Table();
            g_hash_table_insert(types, key, IntPtr.Zero); // 0: the attribute is text
            attributes = Table();
            g_hash_table_insert(attributes, key, value);
            schema = secret_schema_newv(SchemaName, 0, types);
            var cancel = g_cancellable_new();
            try
            {
                using var done = new ManualResetEventSlim();
                var limit = new Thread(() => { if (!done.Wait(_wait)) g_cancellable_cancel(cancel); }) { IsBackground = true, Name = "Keyring time limit" };
                limit.Start();
                try { return call(schema, attributes, cancel); }
                finally { done.Set(); limit.Join(); }
            }
            finally { g_object_unref(cancel); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { LastError = e.Message; return null; }
        finally
        {
            if (schema != IntPtr.Zero) secret_schema_unref(schema);
            if (types != IntPtr.Zero) g_hash_table_destroy(types);
            if (attributes != IntPtr.Zero) g_hash_table_destroy(attributes);
            Marshal.FreeCoTaskMem(key);
            Marshal.FreeCoTaskMem(value);
        }
    }

    private void Free(IntPtr error)
    {
        if (error == IntPtr.Zero) return;
        LastError = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8)); // GError: a domain and a code, then the words
        g_error_free(error);
    }

    [DllImport(Glib)] private static extern IntPtr g_hash_table_new(IntPtr hash, IntPtr equal);
    [DllImport(Glib)] private static extern int g_hash_table_insert(IntPtr table, IntPtr key, IntPtr value);
    [DllImport(Glib)] private static extern void g_hash_table_destroy(IntPtr table);
    [DllImport(Glib)] private static extern void g_error_free(IntPtr error);
    [DllImport(Gio)] private static extern IntPtr g_cancellable_new();
    [DllImport(Gio)] private static extern void g_cancellable_cancel(IntPtr cancellable);
    [DllImport(GObject)] private static extern void g_object_unref(IntPtr instance);
    [DllImport(Secret)] private static extern IntPtr secret_schema_newv([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, IntPtr attributeTypes);
    [DllImport(Secret)] private static extern void secret_schema_unref(IntPtr schema);
    [DllImport(Secret)] private static extern int secret_password_storev_sync(IntPtr schema, IntPtr attributes, IntPtr collection,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string label, [MarshalAs(UnmanagedType.LPUTF8Str)] string password, IntPtr cancellable, out IntPtr error);
    [DllImport(Secret)] private static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);
    [DllImport(Secret)] private static extern void secret_password_free(IntPtr password);
}
