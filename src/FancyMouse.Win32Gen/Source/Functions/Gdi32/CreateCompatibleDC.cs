internal static Win32Result<HDC> CreateCompatibleDC(HDC hdc)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-createcompatibledc
    // If the function succeeds, the return value is the handle to a memory DC.
    // If the function fails, the return value is NULL.
    return PInvoke.CreateCompatibleDC(hdc)
        .SuccessIsNotNull();
}
