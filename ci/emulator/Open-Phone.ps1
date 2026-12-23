# Lets every app on the mounted phone change the settings of the search key, as on a phone with "Root Access".
# Apps need two things: a right for them, and a low integrity label, because otherwise Windows refuses them any change.
Add-Type -Namespace Native -Name Label -MemberDefinition @'
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, out IntPtr descriptor, IntPtr size);
[DllImport("advapi32.dll", SetLastError = true)] static extern bool GetSecurityDescriptorSacl(IntPtr descriptor, out bool present, out IntPtr acl, out bool defaulted);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint SetNamedSecurityInfoW(string name, int type, uint what, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);
public static uint Low(string key) {
    IntPtr descriptor, acl; bool present, defaulted;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;CI;NW;;;LW)", 1, out descriptor, IntPtr.Zero)) return (uint)Marshal.GetLastWin32Error();
    GetSecurityDescriptorSacl(descriptor, out present, out acl, out defaulted);
    return SetNamedSecurityInfoW(key, 4, 0x10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, acl);
}
'@

function Open-Key([string]$Key) { # below HKLM
    $acl = Get-Acl "Registry::HKEY_LOCAL_MACHINE\$Key"
    foreach ($sid in 'S-1-1-0', 'S-1-15-2-1') {
        $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule (New-Object Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit', 'None', 'Allow'))
    }
    Set-Acl "Registry::HKEY_LOCAL_MACHINE\$Key" $acl
    Write-Host "Label of ${Key}: $([Native.Label]::Low("MACHINE\$Key"))"
}

# Only the folder itself, so that new files get the rights that Windows passes on there.
function Open-Folder([string]$Folder) {
    foreach ($sid in '*S-1-1-0', '*S-1-15-2-1') { icacls $Folder /grant "${sid}:(RX,W,DC)" /Q | Write-Host }
    icacls $Folder /setintegritylevel L | Write-Host
}
