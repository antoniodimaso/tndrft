using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;

namespace tndrft.Avalonia.Editor;

[SupportedOSPlatform("windows")]
internal static class WindowsEditorPdfPrinter
{
    // Slot in the WebView2 SDK's ICoreWebView2 ABI, including IUnknown's three entries.
    private const int CallDevToolsProtocolMethodSlot = 36;
    private const string PrintOptions = """
        {"preferCSSPageSize":true,"printBackground":true,"displayHeaderFooter":false,
         "marginTop":0,"marginBottom":0,"marginLeft":0,"marginRight":0,"scale":1}
        """;

    public static async Task<byte[]> PrintAsync(NativeWebView view, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (view.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle handle ||
            handle.CoreWebView2 == IntPtr.Zero)
            throw new InvalidDataException("The print editor requires a WebView2 renderer.");

        var (status, result) = await StartPrint(handle.CoreWebView2).WaitAsync(cancellationToken);
        if (status < 0)
            throw new InvalidDataException($"WebView2 could not print the page (HRESULT 0x{status:X8}).");
        if (result is null)
            throw new InvalidDataException("WebView2 did not return a print response.");
        // JSON parsing and base64 decoding can be substantial for pages containing images.
        return await Task.Run(() => ReadPdf(result), cancellationToken);
    }

    private static Task<(int Status, string? Json)> StartPrint(IntPtr webView)
    {
        var table = Marshal.ReadIntPtr(webView);
        var method = Marshal.GetDelegateForFunctionPointer<CallDevToolsProtocolMethod>(
            Marshal.ReadIntPtr(table, CallDevToolsProtocolMethodSlot * IntPtr.Size));
        var completion = new PrintCompletion();
        var callback = Marshal.GetComInterfaceForObject<PrintCompletion, IPrintCompletion>(completion);
        try
        {
            var status = method(webView, "Page.printToPDF", PrintOptions, callback);
            if (status < 0)
                throw new InvalidDataException($"WebView2 could not start printing (HRESULT 0x{status:X8}).");
            return completion.Result.Task;
        }
        finally
        {
            Marshal.Release(callback);
        }
    }

    private static byte[] ReadPdf(string result)
    {
        try
        {
            using var json = JsonDocument.Parse(result);
            if (json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == JsonValueKind.String &&
                data.TryGetBytesFromBase64(out var bytes) &&
                bytes.AsSpan().StartsWith("%PDF-"u8))
                return bytes;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("WebView2 returned an invalid print response.", exception);
        }
        throw new InvalidDataException("WebView2 did not return printable PDF data.");
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int CallDevToolsProtocolMethod(IntPtr self, string method, string options, IntPtr callback);

    [ComImport, Guid("5C4889F0-5EF6-4C5A-952C-D8F1B92D0574")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPrintCompletion
    {
        [PreserveSig]
        int Invoke(int status, [MarshalAs(UnmanagedType.LPWStr)] string? result);
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class PrintCompletion : IPrintCompletion
    {
        public TaskCompletionSource<(int Status, string? Json)> Result { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Invoke(int status, string? result)
        {
            Result.TrySetResult((status, result));
            return 0;
        }
    }
}
