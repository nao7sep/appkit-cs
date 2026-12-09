using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AppKit.Avalonia.Platform;

/// <summary>
/// Minimal macOS Objective-C runtime interop (<c>/usr/lib/libobjc.A.dylib</c>) used by
/// <see cref="MacMenuBar"/>, <see cref="SessionEnd"/>, <see cref="MacDisplayWake"/>, and
/// <see cref="AppKitLanguageAlign"/>.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class ObjC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    /// <summary>ObjC method type encoding for <c>BOOL method(id sender)</c> (<c>B</c> on ARM64, <c>c</c> on x64).</summary>
    public static readonly string BoolMethodTypes =
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "B@:@" : "c@:@";

    /// <summary>ObjC method type encoding for <c>void method(id sender)</c>.</summary>
    public const string ActionMethodTypes = "v@:@";

    public static IntPtr Class(string name) => objc_getClass(name);

    public static IntPtr Sel(string name) => sel_registerName(name);

    public static string SelectorName(IntPtr selector)
    {
        if (selector == IntPtr.Zero)
        {
            return string.Empty;
        }

        var ptr = sel_getName(selector);
        return Marshal.PtrToStringAnsi(ptr) ?? string.Empty;
    }

    public static string String(IntPtr nsString)
    {
        if (nsString == IntPtr.Zero)
        {
            return string.Empty;
        }

        var utf8 = Send(nsString, "UTF8String");
        return Marshal.PtrToStringUTF8(utf8) ?? string.Empty;
    }

    /// <summary>Allocates a retained <c>NSString</c>; wrap in <see cref="OwnedObject"/> to release cleanly.</summary>
    public static IntPtr NSString(string text)
    {
        var allocated = Send(Class("NSString"), "alloc");
        return objc_msgSend_utf8(allocated, Sel("initWithUTF8String:"), text);
    }

    public static IntPtr DefineClass(string name, string superclass, Action<IntPtr> define)
    {
        var existing = Class(name);
        if (existing != IntPtr.Zero)
        {
            return existing;
        }

        var super = Class(superclass);
        var pair = objc_allocateClassPair(super, name, 0);
        if (pair == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Could not allocate Objective-C class '{name}'.");
        }

        try
        {
            define(pair);
            objc_registerClassPair(pair);
            return pair;
        }
        catch
        {
            objc_disposeClassPair(pair);
            throw;
        }
    }

    public static bool AddMethod(IntPtr cls, string selector, Delegate implementation, string types)
    {
        var imp = Marshal.GetFunctionPointerForDelegate(implementation);
        return class_addMethod(cls, Sel(selector), imp, types) != 0;
    }

    public static IntPtr AutoreleasePoolPush() => objc_autoreleasePoolPush();

    public static void AutoreleasePoolPop(IntPtr pool) => objc_autoreleasePoolPop(pool);

    public static IntPtr Send(IntPtr receiver, string selector) =>
        objc_msgSend(receiver, Sel(selector));

    public static IntPtr Send(IntPtr receiver, string selector, IntPtr arg1) =>
        objc_msgSend(receiver, Sel(selector), arg1);

    public static IntPtr Send(IntPtr receiver, string selector, IntPtr arg1, IntPtr arg2) =>
        objc_msgSend(receiver, Sel(selector), arg1, arg2);

    public static IntPtr Send(IntPtr receiver, string selector, IntPtr arg1, IntPtr arg2, IntPtr arg3) =>
        objc_msgSend(receiver, Sel(selector), arg1, arg2, arg3);

    public static IntPtr Send(IntPtr receiver, string selector, IntPtr arg1, IntPtr arg2, IntPtr arg3, IntPtr arg4) =>
        objc_msgSend(receiver, Sel(selector), arg1, arg2, arg3, arg4);

    public static IntPtr SendWithIndex(IntPtr receiver, string selector, ulong value) =>
        objc_msgSend_ulong_ret_ptr(receiver, Sel(selector), value);

    public static IntPtr SendWithCode(IntPtr receiver, string selector, uint code) =>
        objc_msgSend_uint_ret_ptr(receiver, Sel(selector), code);

    public static ulong SendForUInt(IntPtr receiver, string selector) =>
        objc_msgSend_ret_ulong(receiver, Sel(selector));

    public static void SendUInt(IntPtr receiver, string selector, ulong value) =>
        objc_msgSend_void_ulong(receiver, Sel(selector), value);

    public static bool SendForBool(IntPtr receiver, string selector, IntPtr arg1) =>
        objc_msgSend_ret_byte(receiver, Sel(selector), arg1) != 0;

    public static bool SendForBool(
        IntPtr receiver,
        string selector,
        IntPtr arg1,
        IntPtr arg2,
        out IntPtr error) =>
        objc_msgSend_ret_byte_err(receiver, Sel(selector), arg1, arg2, out error) != 0;

    /// <summary>RAII wrapper that sends <c>release</c> to a retained Objective-C object on disposal.</summary>
    public struct OwnedObject : IDisposable
    {
        public IntPtr Pointer { get; private set; }

        public OwnedObject(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
            {
                throw new InvalidOperationException("Objective-C object pointer cannot be null.");
            }

            Pointer = pointer;
        }

        public void Dispose()
        {
            var ptr = Pointer;
            if (ptr != IntPtr.Zero)
            {
                Pointer = IntPtr.Zero;
                Send(ptr, "release");
            }
        }
    }

    [DllImport(Library, CharSet = CharSet.Ansi)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(Library, CharSet = CharSet.Ansi)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(Library)]
    private static extern IntPtr sel_getName(IntPtr selector);

    [DllImport(Library, CharSet = CharSet.Ansi)]
    private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nuint extraBytes);

    [DllImport(Library)]
    private static extern void objc_registerClassPair(IntPtr cls);

    [DllImport(Library)]
    private static extern void objc_disposeClassPair(IntPtr cls);

    [DllImport(Library, CharSet = CharSet.Ansi)]
    private static extern byte class_addMethod(IntPtr cls, IntPtr selector, IntPtr imp, string types);

    [DllImport(Library)]
    private static extern IntPtr objc_autoreleasePoolPush();

    [DllImport(Library)]
    private static extern void objc_autoreleasePoolPop(IntPtr pool);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2, IntPtr arg3);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2, IntPtr arg3, IntPtr arg4);

    [DllImport(Library, EntryPoint = "objc_msgSend", CharSet = CharSet.Ansi)]
    private static extern IntPtr objc_msgSend_utf8(
        IntPtr receiver,
        IntPtr selector,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend_ulong_ret_ptr(IntPtr receiver, IntPtr selector, ulong value);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend_uint_ret_ptr(IntPtr receiver, IntPtr selector, uint code);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern ulong objc_msgSend_ret_ulong(IntPtr receiver, IntPtr selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_void_ulong(IntPtr receiver, IntPtr selector, ulong value);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern byte objc_msgSend_ret_byte(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern byte objc_msgSend_ret_byte_err(
        IntPtr receiver,
        IntPtr selector,
        IntPtr arg1,
        IntPtr arg2,
        out IntPtr error);
}
