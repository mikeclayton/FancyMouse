internal static unsafe Win32Result<HANDLE> LoadImage(HINSTANCE hInst, string name, GDI_IMAGE_TYPE type, int cx, int cy, IMAGE_FLAGS fuLoad)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-loadimagew
    // If the function succeeds, the return value is the handle of the newly loaded image.
    // If the function fails, the return value is NULL. To get extended error information, call GetLastError.
    //
    // this wraps the raw HINSTANCE overload rather than CsWin32's SafeHandle one, for the same
    // reason as CreateWindowEx - the instance handle callers pass isn't an owned handle.
    fixed (char* namePtr = name)
    {
        return PInvoke.LoadImage(hInst, namePtr, type, cx, cy, fuLoad)
            .SuccessIsNotNull()
            .WithLastError();
    }
}
