using System.Runtime.InteropServices;

namespace CodexMeter.App.Interop;

// Keep taskbar and Muse on the same native UIA API. Loading the legacy WPF
// automation client prevents subsequent discovery of WebView2 descendants.
internal static class NativeUia
{
    internal const int Descendants = 4, ControlType = 30003, Name = 30005;
    internal const int ProcessId = 30002, Offscreen = 30022, Bounds = 30001;
    internal const int Button = 50000, Edit = 50004;

    internal static IUIAutomation Create()
    {
        var type = Type.GetTypeFromCLSID(new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"))!;
        return (IUIAutomation)Activator.CreateInstance(type)!;
    }

    // Minimal subset of Windows SDK UIAutomationClient.h. Gaps preserve native vtable slots.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomation
    {
        void _VtblGap1_3();
        IElement ElementFromHandle(nint hwnd);
        void _VtblGap2_9();
        IWalker RawViewWalker();
        void _VtblGap3_6();
        [return: MarshalAs(UnmanagedType.Interface)]
        object Condition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
        void _VtblGap4_4();
        [return: MarshalAs(UnmanagedType.Interface)]
        object Or([MarshalAs(UnmanagedType.Interface)] object left, [MarshalAs(UnmanagedType.Interface)] object right);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IElements
    {
        int Length();
        IElement At(int index);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IElement
    {
        void _VtblGap1_2();
        IElement? FindFirst(int scope, [MarshalAs(UnmanagedType.Interface)] object condition);
        IElements FindAll(int scope, [MarshalAs(UnmanagedType.Interface)] object condition);
        void _VtblGap2_3();
        [return: MarshalAs(UnmanagedType.Struct)]
        object Property(int id);
        void _VtblGap3_5();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object? Pattern(int id);
    }

    [ComImport, Guid("619BE086-1F4E-4EE4-BAFA-210128738730"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IExpandCollapse
    {
        void Expand();
        void Collapse();
        int State();
    }

    [ComImport, Guid("FB377FBE-8EA6-46D5-9C73-6499642D3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IInvoke
    {
        void Invoke();
    }

    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWalker
    {
        void _VtblGap1_3();
        IElement? Next(IElement element);
    }
}
