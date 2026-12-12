# Dot-source this at the top of a script test (#447).
# Windows PowerShell 5.1 started from Git Bash or PowerShell 7 inherits a PSModulePath that lists PowerShell 7's
# module folders first. Windows PowerShell then loads PowerShell 7's Microsoft.PowerShell.Utility, which has no
# Get-FileHash there, and a test fails although the code under test is fine. This drops the PowerShell 7 folders
# (a folder "...\PowerShell\Modules" or "...\PowerShell\7...\Modules", such as "7" or "7-preview"; the folder name must
# be exactly "PowerShell", so a "WindowsPowerShell" folder never matches), for this process and every process it
# starts. Under PowerShell 7 itself it changes nothing.
if ($PSVersionTable.PSEdition -eq 'Desktop' -and $env:PSModulePath) {
    $env:PSModulePath = (
        $env:PSModulePath -split ';' |
            Where-Object { $_ -and $_ -notmatch '\\PowerShell(\\7[^\\]*)?\\Modules\\?$' }
    ) -join ';'
}
