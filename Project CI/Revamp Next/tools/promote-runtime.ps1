#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('BuildCandidate', 'VerifyCandidate', 'Promote', 'Status')]
    [string] $Mode = 'Status',
    [string] $CandidatePath,
    [string] $RuntimeRoot = (Join-Path $env:USERPROFILE 'Apps\RevampNext')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$SourceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Invoke-Checked([string] $Program, [string[]] $Arguments) {
    & $Program @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Program thất bại: $LASTEXITCODE" }
}

function Get-TextDigest([string] $Text) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text))).ToLowerInvariant()
}

function Get-TreeDigest([string] $Root, [string[]] $Exclude = @()) {
    $lines = foreach ($file in (Get-ChildItem -LiteralPath $Root -File -Recurse -Force | Sort-Object FullName)) {
        $relative = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        if ($relative -in $Exclude) { continue }
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Không chấp nhận file liên kết.' }
        "$relative`t$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant())"
    }
    Get-TextDigest ($lines -join "`n")
}

function Get-SourceState {
    $head = & git -C $SourceRoot rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Không đọc được Git HEAD.' }
    $dirty = @(& git -C $SourceRoot status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0) { throw 'Không đọc được working tree.' }
    # Hash byte thực tế của toàn bộ input source/test/tool; không hash bin/obj/data.
    $paths = @(& git -C $SourceRoot -c core.quotepath=false ls-files --cached --others --exclude-standard -- src tests tools RevampNext.sln .gitignore)
    if ($LASTEXITCODE -ne 0) { throw 'Không liệt kê được input source.' }
    $lines = foreach ($relative in ($paths | Sort-Object -Unique)) {
        $file = Join-Path $SourceRoot $relative
        if (Test-Path -LiteralPath $file -PathType Leaf) {
            "$relative`t$((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant())"
        } else { "$relative`tDELETED" }
    }
    [pscustomobject]@{
        gitCommit = "$head"
        workingTreeDirty = ($dirty.Count -gt 0)
        sourceStateDigest = Get-TextDigest ($lines -join "`n")
    }
}

function Assert-NoLinks([string] $Root) {
    foreach ($item in @((Get-Item -LiteralPath $Root)) + @(Get-ChildItem -LiteralPath $Root -Recurse -Force)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Không chấp nhận liên kết: $($item.FullName)" }
    }
}

function Assert-Candidate([string] $Path, [switch] $RequireVerified) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { throw 'Không có thư mục candidate.' }
    Assert-NoLinks $Path
    $required = @('RevampNext.App.exe', 'RevampNext.App.dll', 'RevampNext.Core.dll',
        'RevampNext.App.deps.json', 'RevampNext.App.runtimeconfig.json', 'version.json',
        'SemanticPackage/manifest.json', 'SemanticPackage/SKILL.md')
    foreach ($relative in $required) {
        $file = Join-Path $Path $relative
        if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
            throw "Candidate thiếu file: $relative"
        }
    }
    $version = Get-Content -LiteralPath (Join-Path $Path 'version.json') -Raw | ConvertFrom-Json
    if ($version.gitCommit -notmatch '^[0-9a-f]{40}$' -or $version.workingTreeDirty -isnot [bool] -or
        $version.sourceStateDigest -notmatch '^[0-9a-f]{64}$' -or $version.configuration -ne 'Release' -or
        -not $version.builtAtUtc -or $version.candidateDigest -notmatch '^[0-9a-f]{64}$') {
        throw 'Provenance không hợp lệ.'
    }
    if ($RequireVerified -and -not $version.verifiedAtUtc) { throw 'Candidate chưa được verify.' }
    if ((Get-TreeDigest $Path @('version.json')) -ne $version.candidateDigest) { throw 'Digest candidate không khớp.' }
    $manifest = Get-Content -LiteralPath (Join-Path $Path 'SemanticPackage/manifest.json') -Raw | ConvertFrom-Json
    foreach ($key in @('core', 'history', 'architecture', 'verification', 'handoff')) {
        if ($key -notin @($manifest.files.key)) { throw "Semantic package thiếu key: $key" }
    }
    foreach ($entry in $manifest.files) {
        $packageRoot = [IO.Path]::GetFullPath((Join-Path $Path 'SemanticPackage')) + [IO.Path]::DirectorySeparatorChar
        $file = [IO.Path]::GetFullPath((Join-Path $packageRoot $entry.packaged_resource_path))
        if (-not $file.StartsWith($packageRoot, [StringComparison]::OrdinalIgnoreCase) -or
            -not (Test-Path -LiteralPath $file -PathType Leaf) -or
            (Get-Item -LiteralPath $file).Length -ne $entry.byte_size -or
            (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.sha256) {
            throw 'Semantic package thiếu hoặc sai hash.'
        }
    }
    return $version
}

function Assert-AppClosed {
    if (@(Get-Process -Name 'RevampNext.App' -ErrorAction SilentlyContinue).Count -gt 0) {
        throw 'RevampNext.App đang chạy. Hãy đóng ứng dụng trước khi promotion; công cụ không kill process.'
    }
}

function Invoke-RuntimeSmoke([string] $Path, [switch] $Official) {
    Assert-AppClosed
    $arguments = @()
    $dataRoot = Join-Path $SourceRoot ('artifacts/smoke/' + [guid]::NewGuid().ToString('N'))
    if (-not $Official) { $arguments = @('--data-root', ('"' + $dataRoot + '"')) }
    else { $dataRoot = Join-Path $env:LOCALAPPDATA 'RevampNext' }
    $start = @{ FilePath = (Join-Path $Path 'RevampNext.App.exe'); WorkingDirectory = $env:TEMP; PassThru = $true }
    if ($arguments.Count) { $start.ArgumentList = $arguments }
    $process = Start-Process @start
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(20)
        do {
            Start-Sleep -Milliseconds 250
            $process.Refresh()
            if ($process.HasExited) { throw "Ứng dụng thoát sớm: $($process.ExitCode)" }
        } until ($process.MainWindowHandle -ne 0 -or [DateTime]::UtcNow -ge $deadline)
        if ($process.MainWindowHandle -eq 0) { throw 'MainWindow không mở trong 20 giây.' }
        Start-Sleep -Seconds 2
        $process.Refresh()
        if ($process.HasExited -or -not (Test-Path -LiteralPath (Join-Path $dataRoot 'issues') -PathType Container)) {
            throw 'Smoke thất bại: process/data store.'
        }
        Write-Host "Smoke PASS: PID=$($process.Id); MainWindow=$($process.MainWindowHandle); dataRoot=$dataRoot"
    } finally {
        if (-not $process.HasExited) {
            if (-not $process.CloseMainWindow() -or -not $process.WaitForExit(10000)) {
                throw "Không đóng được cửa sổ smoke PID=$($process.Id). Hãy đóng ứng dụng; không kill process."
            }
        }
        $process.Dispose()
    }
}

function Assert-RuntimeRoot([string] $Root) {
    $repo = (& git -C $SourceRoot rev-parse --show-toplevel).Replace('/', '\').TrimEnd('\')
    if ($LASTEXITCODE -ne 0) { throw 'Không xác định được repository.' }
    $full = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    if ($full -eq $repo -or $full.StartsWith($repo + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $full -eq [IO.Path]::GetPathRoot($full).TrimEnd('\')) { throw 'Runtime phải nằm ngoài repository và không phải root ổ đĩa.' }
    # Không đi qua junction/symlink ở bất kỳ ancestor nào.
    $cursor = $full
    while ($cursor) {
        if ((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Runtime path không được đi qua liên kết.'
        }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
    return $full
}

function Remove-RuntimeChild([string] $Root, [string] $Name) {
    if ($Name -notin @('staging', 'previous')) { throw 'Không được xóa đường dẫn này.' }
    $child = [IO.Path]::GetFullPath((Join-Path $Root $Name))
    if ([IO.Path]::GetDirectoryName($child) -ne $Root) { throw 'Đường dẫn vượt runtime root.' }
    if (Test-Path -LiteralPath $child) {
        Assert-NoLinks $child
        Remove-Item -LiteralPath $child -Recurse -Force
    }
}

function Publish-Candidate {
    $before = Get-SourceState
    if (-not $CandidatePath) { $script:CandidatePath = Join-Path $SourceRoot ('artifacts/candidates/' + [guid]::NewGuid().ToString('N')) }
    $script:CandidatePath = [IO.Path]::GetFullPath($CandidatePath)
    # Build không được ghi vào official runtime hay đè candidate cũ.
    $candidateArea = [IO.Path]::GetFullPath((Join-Path $SourceRoot 'artifacts/candidates')) + '\'
    if (-not $CandidatePath.StartsWith($candidateArea, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $CandidatePath)) {
        throw 'Candidate mới phải nằm dưới artifacts/candidates và chưa tồn tại.'
    }
    Invoke-Checked dotnet @('build', (Join-Path $SourceRoot 'RevampNext.sln'), '-c', 'Release')
    Invoke-Checked dotnet @('test', (Join-Path $SourceRoot 'tests/RevampNext.Tests'), '-c', 'Release', '--no-build', '--no-restore', '--filter', 'Category!=LiveSmoke&Category!=Qualification')
    Invoke-Checked (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'test-promotion.ps1'))
    Invoke-Checked git @('-C', $SourceRoot, 'diff', '--check')
    Invoke-Checked dotnet @('publish', (Join-Path $SourceRoot 'src/RevampNext.App'), '-c', 'Release', '--no-restore', '--self-contained', 'false', '-o', $CandidatePath)
    $after = Get-SourceState
    if ($before.gitCommit -ne $after.gitCommit -or $before.sourceStateDigest -ne $after.sourceStateDigest -or $before.workingTreeDirty -ne $after.workingTreeDirty) {
        throw 'Source thay đổi trong lúc build; không cấp provenance cho candidate.'
    }
    [ordered]@{
        gitCommit = $before.gitCommit
        workingTreeDirty = $before.workingTreeDirty
        sourceStateDigest = $before.sourceStateDigest
        builtAtUtc = [DateTime]::UtcNow.ToString('o')
        configuration = 'Release'
        candidateDigest = Get-TreeDigest $CandidatePath
        verifiedAtUtc = $null
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $CandidatePath 'version.json') -Encoding utf8NoBOM
    $null = Assert-Candidate $CandidatePath
    Write-Host "Candidate đã publish, chưa verify/promote: $CandidatePath"
}

function Promote-Candidate([string] $Candidate, [string] $Root) {
    $Root = Assert-RuntimeRoot $Root
    $Candidate = [IO.Path]::GetFullPath($Candidate).TrimEnd('\')
    if ($Candidate -eq $Root -or $Candidate.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $Root.StartsWith($Candidate + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Candidate và runtime không được chồng lấn.' }
    $null = Assert-Candidate $Candidate -RequireVerified
    Assert-AppClosed
    $null = New-Item -ItemType Directory -Path $Root -Force
    # Khóa các lần promote đồng thời. Build/Verify/Status không thay current.
    $lock = [IO.File]::Open((Join-Path $Root 'promotion.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        $current = Join-Path $Root 'current'
        $previous = Join-Path $Root 'previous'
        $staging = Join-Path $Root 'staging'
        if (Test-Path -LiteralPath $current) { $null = Assert-Candidate $current -RequireVerified }
        if (-not (Test-Path -LiteralPath $current) -and (Test-Path -LiteralPath $previous)) {
            throw 'Có previous nhưng thiếu current; cần khôi phục previous trước khi promote.'
        }
        Remove-RuntimeChild $Root 'staging'
        $null = New-Item -ItemType Directory -Path $staging
        Get-ChildItem -LiteralPath $Candidate -Force | Copy-Item -Destination $staging -Recurse -Force
        $null = Assert-Candidate $staging -RequireVerified
        if ((Get-TreeDigest $Candidate) -ne (Get-TreeDigest $staging)) { throw 'Copy staging không đầy đủ.' }
        Assert-AppClosed
        Remove-RuntimeChild $Root 'previous'
        $moved = $false
        try {
            if (Test-Path -LiteralPath $current) {
                Move-Item -LiteralPath $current -Destination $previous
                $moved = $true
            }
            Move-Item -LiteralPath $staging -Destination $current
        } catch {
            if ($moved -and -not (Test-Path -LiteralPath $current)) { Move-Item -LiteralPath $previous -Destination $current }
            throw
        }
        Write-Host "Đã promote toàn bộ publish unit: $current"
    } finally { $lock.Dispose() }
}

function Get-RuntimeStatus([string] $Root) {
    $source = Get-SourceState
    $official = $null
    $match = 'SOURCE != OFFICIAL'
    if (Test-Path -LiteralPath (Join-Path $Root 'current')) {
        $official = Assert-Candidate (Join-Path $Root 'current') -RequireVerified
        if ($source.gitCommit -eq $official.gitCommit -and $source.sourceStateDigest -eq $official.sourceStateDigest) {
            $match = 'SOURCE == OFFICIAL'
        }
    }
    [pscustomobject]@{ source = $source; official = $official; comparison = $match }
}

if ($MyInvocation.InvocationName -ne '.') {
    switch ($Mode) {
        'BuildCandidate' { Publish-Candidate }
        'VerifyCandidate' {
            if (-not $CandidatePath) { throw 'Cần CandidatePath.' }
            $version = Assert-Candidate $CandidatePath
            Invoke-RuntimeSmoke $CandidatePath
            # Ràng buộc dấu verify với đúng payload vừa chạy.
            $null = Assert-Candidate $CandidatePath
            $version.verifiedAtUtc = [DateTime]::UtcNow.ToString('o')
            $version | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $CandidatePath 'version.json') -Encoding utf8NoBOM
            Write-Host 'CANDIDATE VERIFIED; current không thay đổi.'
        }
        'Promote' {
            if (-not $CandidatePath) { throw 'Cần CandidatePath.' }
            Promote-Candidate $CandidatePath $RuntimeRoot
        }
        'Status' { Get-RuntimeStatus $RuntimeRoot | ConvertTo-Json -Depth 5 }
    }
}
