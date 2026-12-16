internal static unsafe Win32Result<int> GetObject(HGDIOBJ h, int c, void* pv)
{
    // https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-getobjectw
    // If the function succeeds, and pv is a valid pointer, the return value is the number of bytes stored into the buffer.
    // If the function succeeds, and pv is NULL, the return value is the number of bytes required to hold the information the function would store into the buffer.
    // If the function fails, the return value is zero.
    return PInvoke.GetObject(h, c, pv)
        .SuccessIsNonZero();
}
