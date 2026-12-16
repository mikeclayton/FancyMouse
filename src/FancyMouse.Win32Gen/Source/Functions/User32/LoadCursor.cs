internal static Win32Result<HCURSOR> LoadCursor(HINSTANCE hInstance, PCWSTR lpCursorName)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-loadcursorw
    // If the function succeeds, the return value is the handle to the newly loaded cursor.
    // If the function fails, the return value is NULL. To get extended error information, call GetLastError.
    // This function returns a shared cursor - it must not be destroyed.
    return PInvoke.LoadCursor(hInstance, lpCursorName)
        .SuccessIsNotNull()
        .WithLastError();
}
