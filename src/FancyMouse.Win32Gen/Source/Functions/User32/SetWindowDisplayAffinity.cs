internal static Win32Result<BOOL> SetWindowDisplayAffinity(HWND hWnd, WINDOW_DISPLAY_AFFINITY dwAffinity)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity
    // If the function succeeds, it returns TRUE.
    // If the function fails, it returns FALSE. To get extended error information, call GetLastError.
    return PInvoke.SetWindowDisplayAffinity(hWnd, dwAffinity)
        .SuccessIsNonZero()
        .WithLastError();
}
