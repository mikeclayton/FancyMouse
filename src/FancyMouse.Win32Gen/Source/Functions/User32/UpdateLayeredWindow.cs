internal static unsafe Win32Result<BOOL> UpdateLayeredWindow(
    HWND hWnd,
    HDC hdcDst,
    global::System.Drawing.Point* pptDst,
    SIZE* psize,
    HDC hdcSrc,
    global::System.Drawing.Point* pptSrc,
    COLORREF crKey,
    BLENDFUNCTION* pblend,
    UPDATE_LAYERED_WINDOW_FLAGS dwFlags)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-updatelayeredwindow
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    return PInvoke.UpdateLayeredWindow(hWnd, hdcDst, pptDst, psize, hdcSrc, pptSrc, crKey, pblend, dwFlags)
        .SuccessIsNonZero()
        .WithLastError();
}
