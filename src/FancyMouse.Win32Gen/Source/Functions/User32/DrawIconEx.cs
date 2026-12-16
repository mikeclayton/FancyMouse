internal static Win32Result<BOOL> DrawIconEx(HDC hdc, int xLeft, int yTop, HICON hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, HBRUSH hbrFlickerFreeDraw, DI_FLAGS diFlags)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-drawiconex
    // If the function succeeds, the return value is nonzero.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    return PInvoke.DrawIconEx(hdc, xLeft, yTop, hIcon, cxWidth, cyWidth, istepIfAniCur, hbrFlickerFreeDraw, diFlags)
        .SuccessIsNonZero()
        .WithLastError();
}
