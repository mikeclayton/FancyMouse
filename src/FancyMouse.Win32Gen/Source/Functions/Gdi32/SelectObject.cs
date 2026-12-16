internal static Win32Result<HGDIOBJ> SelectObject(HDC hdc, HGDIOBJ h)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-selectobject
    // If the selected object is not a region and the function succeeds, the return value
    // is a handle to the object being replaced.
    // If an error occurs and the selected object is not a region, the return value is NULL.
    return PInvoke.SelectObject(hdc, h)
        .SuccessIsNotNull();
}
