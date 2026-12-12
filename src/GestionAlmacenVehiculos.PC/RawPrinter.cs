using System.Runtime.InteropServices;

namespace GestionAlmacenVehiculos.PC;

internal static class RawPrinter
{
    public static void Send(string printerName, byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            throw new InvalidOperationException("Indica el nombre de la impresora.");
        }

        if (bytes is not { Length: > 0 })
        {
            throw new InvalidOperationException("La etiqueta ZPL está vacía.");
        }

        if (!OpenPrinter(printerName.Trim(), out var handle, IntPtr.Zero))
        {
            throw new InvalidOperationException("No se pudo abrir la impresora.");
        }

        try
        {
            var doc = new DocInfo { pDocName = "Etiqueta", pDataType = "RAW" };
            if (!StartDocPrinter(handle, 1, ref doc))
            {
                throw new InvalidOperationException("La impresora no aceptó el documento.");
            }

            try
            {
                if (!StartPagePrinter(handle) || !WritePrinter(handle, bytes, bytes.Length, out var written) || written != bytes.Length)
                {
                    throw new InvalidOperationException("No se pudo enviar el ZPL.");
                }

                EndPagePrinter(handle);
            }
            finally
            {
                EndDocPrinter(handle);
            }
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartDocPrinter(IntPtr hPrinter, int level, ref DocInfo pDocInfo);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, byte[] pBytes, int dwCount, out int dwWritten);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo
    {
        public string pDocName;
        public string? pOutputFile;
        public string pDataType;
    }
}
