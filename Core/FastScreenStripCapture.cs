using System.Runtime.InteropServices;
using AutoBotJazzRoblox.Native;

namespace AutoBotJazzRoblox.Core;

public sealed unsafe class FastScreenStripCapture : IDisposable
{
    private IntPtr _hdcScreen;
    private IntPtr _hdcMem;
    private IntPtr _hBitmap;
    private IntPtr _hOldBitmap;
    private IntPtr _bits;
    private bool _disposed;

    public int OriginX { get; }
    public int OriginY { get; }
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public byte* BasePtr => (byte*)_bits.ToPointer();

    public FastScreenStripCapture(int originX, int originY, int width, int height)
    {
        OriginX = originX;
        OriginY = originY;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        Stride = Width * 4;

        _hdcScreen = Win32.GetDC(IntPtr.Zero);
        if (_hdcScreen == IntPtr.Zero)
            throw new InvalidOperationException("Failed to acquire screen DC.");

        _hdcMem = Win32.CreateCompatibleDC(_hdcScreen);
        if (_hdcMem == IntPtr.Zero)
        {
            ReleaseResources();
            throw new InvalidOperationException("Failed to create compatible DC.");
        }

        var bmi = new Win32.BITMAPINFO
        {
            bmiHeader = new Win32.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<Win32.BITMAPINFOHEADER>(),
                biWidth = Width,
                biHeight = -Height, // negative = top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = Win32.BI_RGB
            }
        };

        _hBitmap = Win32.CreateDIBSection(
            _hdcMem,
            ref bmi,
            Win32.DIB_RGB_COLORS,
            out _bits,
            IntPtr.Zero,
            0);

        if (_hBitmap == IntPtr.Zero || _bits == IntPtr.Zero)
        {
            ReleaseResources();
            throw new InvalidOperationException("Failed to create DIB section.");
        }

        _hOldBitmap = Win32.SelectObject(_hdcMem, _hBitmap);
    }

    public bool Capture()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Win32.BitBlt(
            _hdcMem,
            0,
            0,
            Width,
            Height,
            _hdcScreen,
            OriginX,
            OriginY,
            Win32.SRCCOPY);
    }

    private void ReleaseResources()
    {
        if (_hdcMem != IntPtr.Zero && _hOldBitmap != IntPtr.Zero)
        {
            Win32.SelectObject(_hdcMem, _hOldBitmap);
            _hOldBitmap = IntPtr.Zero;
        }

        if (_hBitmap != IntPtr.Zero)
        {
            Win32.DeleteObject(_hBitmap);
            _hBitmap = IntPtr.Zero;
        }

        if (_hdcMem != IntPtr.Zero)
        {
            Win32.DeleteDC(_hdcMem);
            _hdcMem = IntPtr.Zero;
        }

        if (_hdcScreen != IntPtr.Zero)
        {
            Win32.ReleaseDC(IntPtr.Zero, _hdcScreen);
            _hdcScreen = IntPtr.Zero;
        }

        _bits = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseResources();
        GC.SuppressFinalize(this);
    }

    ~FastScreenStripCapture()
    {
        ReleaseResources();
    }
}
