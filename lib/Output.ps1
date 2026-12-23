# The rules the build scripts share about artifacts/: which build may write
# there, which output root it may replace, and which programs run from one.
# Dot-source it.

# Takes the lock every build holds while it writes under artifacts/, and waits
# while another build holds it. Windows closes the file of a process that
# ended, so a lock file left on disk blocks nobody.
function Enter-Build([string] $Artifacts) {
    $file = Join-Path $Artifacts 'compilation/build.lock'
    $null = New-Item -ItemType Directory -Path (Split-Path $file) -Force
    while ($true) {
        try { return [IO.File]::Open($file, 'OpenOrCreate', 'ReadWrite', 'None') }
        catch [IO.IOException] {
            # A sharing violation ends with the other build; no other error does.
            if ($_.Exception.HResult -ne 0x80070020) { throw }
            Write-Host 'Waiting for another build to finish...'
            Start-Sleep -Seconds 10
        }
    }
}

# Resolves every link on a file's or folder's full path. artifacts/ is a link,
# so a program started from it can report either spelling.
function Get-RealPath([string] $Path) {
    $parent = [IO.Path]::GetDirectoryName($Path)
    if (-not $parent) { return $Path }
    $entry = [IO.DirectoryInfo]::new([IO.Path]::Combine((Get-RealPath $parent), [IO.Path]::GetFileName($Path)))
    if ($entry.LinkTarget) { return Get-RealPath $entry.ResolveLinkTarget($false).FullName }
    return $entry.FullName
}

function Test-InUse([string] $File) {
    if (-not (Test-Path -LiteralPath $File)) { return $false }
    try { [IO.File]::Open($File, 'Open', 'ReadWrite', 'None').Dispose() }
    catch [IO.IOException] { return $true }
    return $false
}

# Returns the first output root that no running program uses, because Windows
# refuses to replace a running executable and no build may end a person's
# TinyTorrent or a capture. `$Files` receives a root and returns the files that
# a program outside it, such as a benchmark or test host, can have loaded.
function Find-Free([string] $Artifacts, [scriptblock] $Files) {
    # One query, because Get-Process opens every program in turn to read its
    # path, which can take over a minute while the machine is busy.
    $running = @(Get-CimInstance Win32_Process -Property ExecutablePath | Where-Object ExecutablePath |
        ForEach-Object { [IO.Path]::GetDirectoryName($_.ExecutablePath) } | Sort-Object -Unique |
        ForEach-Object { "$(Get-RealPath $_)\" })
    for ($lane = 1; ; ++$lane) {
        $root = if ($lane -eq 1) { $Artifacts } else { Join-Path $Artifacts "lanes\$lane" }
        $bin = "$(Get-RealPath (Join-Path $root 'bin'))\"
        if ($running | Where-Object { $_.StartsWith($bin, [StringComparison]::OrdinalIgnoreCase) }) { continue }
        if (& $Files $root | Where-Object { Test-InUse $_ }) { continue }
        return $root
    }
}

function Find-MSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $msbuild = if (Test-Path -LiteralPath $vswhere) {
        @(& $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe') | Select-Object -First 1
    }
    if (-not $msbuild) {
        throw 'Visual Studio MSBuild could not be found. Install Visual Studio or its Build Tools with the C++ desktop and .NET desktop workloads.'
    }
    return $msbuild
}

# Returns the generated folders outside artifacts/. A project's default globs
# would read them back as source.
function Find-Stray([string] $Repository) {
    $gozler = "$env:ProgramFiles\gozler\gozler.exe"
    if (-not (Test-Path -LiteralPath $gozler)) {
        Write-Warning 'gozler is not installed, so generated output outside artifacts/ was not checked.'
        return
    }
    & $gozler -path $Repository -ad 'regex:^(bin|obj|bin-fl|TestResults)$' '!*\artifacts\*' '!*\3rdParty\*' '!*\.claude\*' -n all
    if ($LASTEXITCODE -ne 0) { Write-Warning "gozler could not check for generated output outside artifacts/ (exit $LASTEXITCODE)." }
}
