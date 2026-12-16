internal static Win32Result<BOOL> DestroyWindow(HWND hWnd)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-destroywindow
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    return PInvoke.DestroyWindow(hWnd)
        .SuccessIsNonZero()
        .WithLastError();
}
