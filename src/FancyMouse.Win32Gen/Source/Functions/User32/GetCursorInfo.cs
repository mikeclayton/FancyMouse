internal static Win32Result<BOOL> GetCursorInfo(ref CURSORINFO pci)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getcursorinfo
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    // The caller must set pci.cbSize to sizeof(CURSORINFO) before calling this function.
    return PInvoke.GetCursorInfo(ref pci)
        .SuccessIsNonZero()
        .WithLastError();
}
