internal static unsafe Win32Result<HBITMAP> CreateDIBSection(HDC hdc, BITMAPINFO* pbmi, DIB_USAGE usage, void** ppvBits, HANDLE hSection, uint offset)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-createdibsection
    // If the function succeeds, the return value is a handle to the newly created DIB,
    // and *ppvBits points to the bitmap bit values.
    // If the function fails, the return value is NULL, and *ppvBits is NULL.
    // To get extended error information, call GetLastError.
    return PInvoke.CreateDIBSection(hdc, pbmi, usage, ppvBits, hSection, offset)
        .SuccessIsNotNull()
        .WithLastError();
}
