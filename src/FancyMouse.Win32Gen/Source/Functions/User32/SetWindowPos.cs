internal static Win32Result<BOOL> SetWindowPos(HWND hWnd, HWND hWndInsertAfter, int X, int Y, int cx, int cy, SET_WINDOW_POS_FLAGS uFlags)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    return PInvoke.SetWindowPos(hWnd, hWndInsertAfter, X, Y, cx, cy, uFlags)
        .SuccessIsNonZero()
        .WithLastError();
}
