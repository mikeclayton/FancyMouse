internal static unsafe Win32Result<BOOL> GetIconInfo(HICON hIcon, ICONINFO* piconinfo)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-geticoninfo
    // If the function succeeds, the return value is nonzero and the function fills in the
    // members of the specified ICONINFO structure.
    // If the function fails, the return value is zero. To get extended error information, call GetLastError.
    // GetIconInfo creates bitmaps for the hbmMask and hbmColor members of ICONINFO.
    // The calling application must manage these bitmaps and delete them when they are no longer necessary.
    return PInvoke.GetIconInfo(hIcon, piconinfo)
        .SuccessIsNonZero()
        .WithLastError();
}
