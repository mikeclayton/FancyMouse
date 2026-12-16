internal static Win32Result<BOOL> DeleteDC(HDC hdc)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-deletedc
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero.
    return PInvoke.DeleteDC(hdc)
        .SuccessIsNonZero();
}
