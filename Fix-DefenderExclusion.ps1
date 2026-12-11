# Fix-DefenderExclusion.ps1
# Run this script ONCE as Administrator to stop Windows Defender locking
# build output DLLs in the SheetLink project.
#
# Right-click this file -> "Run with PowerShell" (it self-elevates).
# ------------------------------------------------------------------

# Self-elevate if not already running as Administrator
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator))
{
    Write-Host "Re-launching as Administrator..." -ForegroundColor Yellow
    Start-Process powershell "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

$paths = @(
    "C:\JSE_CSharp_Projects\SheetLink",
    "C:\JSE_CSharp_Projects\SheetLink\obj",
    "C:\JSE_CSharp_Projects\SheetLink\bin"
)

foreach ($p in $paths)
{
    Write-Host "Adding exclusion: $p" -ForegroundColor Cyan
    Add-MpPreference -ExclusionPath $p
}

Write-Host ""
Write-Host "Done! Defender will no longer lock DLLs in the SheetLink project." -ForegroundColor Green
Write-Host "You may need to do a Clean Solution + Rebuild once to clear leftover locks." -ForegroundColor Yellow
Write-Host ""
Write-Host "Press any key to close..."
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
