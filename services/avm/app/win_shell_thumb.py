"""Windows Explorer native Shell thumbnail extraction via IShellItemImageFactory.

Uses SIIGBF_THUMBNAILONLY so Windows returns real video/media thumbnails from the
system Shell cache (or registered thumbnail providers) and never falls back to a
generic file-type icon. Pure stdlib ctypes + Pillow; returns None on non-Windows
or when Windows cannot produce a thumbnail so callers can fall back to ffmpeg.
"""
from __future__ import annotations

import ctypes
import io
import sys
from pathlib import Path

from PIL import Image

_COINIT_APARTMENTTHREADED = 0x2
_S_OK = 0
_S_FALSE = 1
_RPC_E_CHANGED_MODE = -2147417850  # 0x80010106

_SIIGBF_BIGGERSIZEOK = 0x00000001
_SIIGBF_THUMBNAILONLY = 0x00000008
_BI_RGB = 0
_DIB_RGB_COLORS = 0


if sys.platform == "win32":
    from ctypes import wintypes

    class _GUID(ctypes.Structure):
        _fields_ = [
            ("Data1", wintypes.DWORD),
            ("Data2", wintypes.WORD),
            ("Data3", wintypes.WORD),
            ("Data4", ctypes.c_ubyte * 8),
        ]

    class _SIZE(ctypes.Structure):
        _fields_ = [("cx", wintypes.LONG), ("cy", wintypes.LONG)]

    class _BITMAP(ctypes.Structure):
        _fields_ = [
            ("bmType", wintypes.LONG),
            ("bmWidth", wintypes.LONG),
            ("bmHeight", wintypes.LONG),
            ("bmWidthBytes", wintypes.LONG),
            ("bmPlanes", wintypes.WORD),
            ("bmBitsPixel", wintypes.WORD),
            ("bmBits", ctypes.c_void_p),
        ]

    class _BITMAPINFOHEADER(ctypes.Structure):
        _fields_ = [
            ("biSize", wintypes.DWORD),
            ("biWidth", wintypes.LONG),
            ("biHeight", wintypes.LONG),
            ("biPlanes", wintypes.WORD),
            ("biBitCount", wintypes.WORD),
            ("biCompression", wintypes.DWORD),
            ("biSizeImage", wintypes.DWORD),
            ("biXPelsPerMeter", wintypes.LONG),
            ("biYPelsPerMeter", wintypes.LONG),
            ("biClrUsed", wintypes.DWORD),
            ("biClrImportant", wintypes.DWORD),
        ]

    # IID_IShellItemImageFactory = {bcc18b79-ba16-442f-80c4-8a59c30c463b}
    _IID_IShellItemImageFactory = _GUID(
        0xBCC18B79,
        0xBA16,
        0x442F,
        (ctypes.c_ubyte * 8)(0x80, 0xC4, 0x8A, 0x59, 0xC3, 0x0C, 0x46, 0x3B),
    )

    _ole32 = ctypes.windll.ole32
    _shell32 = ctypes.windll.shell32
    _gdi32 = ctypes.windll.gdi32
    _user32 = ctypes.windll.user32

    _ole32.CoInitializeEx.argtypes = [ctypes.c_void_p, wintypes.DWORD]
    _ole32.CoInitializeEx.restype = ctypes.c_long
    _ole32.CoUninitialize.argtypes = []
    _ole32.CoUninitialize.restype = None

    _shell32.SHCreateItemFromParsingName.argtypes = [
        wintypes.LPCWSTR,
        ctypes.c_void_p,
        ctypes.POINTER(_GUID),
        ctypes.POINTER(ctypes.c_void_p),
    ]
    _shell32.SHCreateItemFromParsingName.restype = ctypes.c_long

    _gdi32.GetObjectW.argtypes = [wintypes.HGDIOBJ, ctypes.c_int, ctypes.c_void_p]
    _gdi32.GetObjectW.restype = ctypes.c_int
    _gdi32.DeleteObject.argtypes = [wintypes.HGDIOBJ]
    _gdi32.DeleteObject.restype = wintypes.BOOL
    _gdi32.GetDIBits.argtypes = [
        wintypes.HDC,
        wintypes.HBITMAP,
        wintypes.UINT,
        wintypes.UINT,
        ctypes.c_void_p,
        ctypes.c_void_p,
        wintypes.UINT,
    ]
    _gdi32.GetDIBits.restype = ctypes.c_int

    _user32.GetDC.argtypes = [wintypes.HWND]
    _user32.GetDC.restype = wintypes.HDC
    _user32.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
    _user32.ReleaseDC.restype = ctypes.c_int

    _ReleaseFn = ctypes.WINFUNCTYPE(wintypes.ULONG, ctypes.c_void_p)
    # On 64-bit Windows, SIZE (8 bytes) is passed by value in a register as a 64-bit struct/int.
    _GetImageFn = ctypes.WINFUNCTYPE(
        ctypes.c_long,
        ctypes.c_void_p,
        _SIZE,
        ctypes.c_int,
        ctypes.POINTER(wintypes.HBITMAP),
    )


def extract_shell_thumbnail(path: Path, max_edge: int = 480) -> bytes | None:
    """Return JPEG bytes from Windows Explorer's Shell thumbnail provider, or None."""
    if sys.platform != "win32":
        return None
    try:
        full_path = str(path.resolve())
    except OSError:
        full_path = str(path)
    if not full_path:
        return None

    co_hr = _ole32.CoInitializeEx(None, _COINIT_APARTMENTTHREADED)
    should_uninit = co_hr in (_S_OK, _S_FALSE)
    if co_hr not in (_S_OK, _S_FALSE, _RPC_E_CHANGED_MODE):
        return None

    factory = ctypes.c_void_p()
    hbitmap = wintypes.HBITMAP()
    hdc = None
    try:
        hr = _shell32.SHCreateItemFromParsingName(
            full_path,
            None,
            ctypes.byref(_IID_IShellItemImageFactory),
            ctypes.byref(factory),
        )
        if hr != 0 or not factory.value:
            return None

        vtable = ctypes.cast(factory, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
        get_image = _GetImageFn(vtable[3])
        size = _SIZE(max_edge, max_edge)
        flags = _SIIGBF_THUMBNAILONLY | _SIIGBF_BIGGERSIZEOK
        hr = get_image(factory, size, flags, ctypes.byref(hbitmap))
        if hr != 0 or not hbitmap.value:
            return None

        bm = _BITMAP()
        if _gdi32.GetObjectW(hbitmap, ctypes.sizeof(bm), ctypes.byref(bm)) == 0:
            return None
        w, h = int(bm.bmWidth), int(bm.bmHeight)
        if w <= 0 or h <= 0 or w > 4096 or h > 4096:
            return None

        bmi = _BITMAPINFOHEADER()
        bmi.biSize = ctypes.sizeof(bmi)
        bmi.biWidth = w
        bmi.biHeight = -h  # top-down DIB
        bmi.biPlanes = 1
        bmi.biBitCount = 32
        bmi.biCompression = _BI_RGB

        buf = ctypes.create_string_buffer(w * h * 4)
        hdc = _user32.GetDC(None)
        if not hdc:
            return None
        lines = _gdi32.GetDIBits(hdc, hbitmap, 0, h, buf, ctypes.byref(bmi), _DIB_RGB_COLORS)
        if lines != h:
            return None

        img = Image.frombuffer("RGB", (w, h), buf, "raw", "BGRX", 0, 1).copy()
        if max(img.width, img.height) > max_edge:
            img.thumbnail((max_edge, max_edge), Image.Resampling.LANCZOS)
        out = io.BytesIO()
        img.save(out, "JPEG", quality=82, subsampling=2)
        return out.getvalue()
    except Exception:
        return None
    finally:
        if hdc:
            _user32.ReleaseDC(None, hdc)
        if hbitmap.value:
            _gdi32.DeleteObject(hbitmap)
        if factory.value:
            try:
                vtable = ctypes.cast(factory, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
                _ReleaseFn(vtable[2])(factory)
            except Exception:
                pass
        if should_uninit:
            _ole32.CoUninitialize()
