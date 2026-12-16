internal static unsafe Win32Result<BOOL> UpdateLayeredWindowIndirect(HWND hWnd, UPDATELAYEREDWINDOWINFO* pULWInfo)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-updatelayeredwindowindirect
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    return PInvoke.UpdateLayeredWindowIndirect(hWnd, pULWInfo)
        .SuccessIsNonZero()
        .WithLastError();
}
