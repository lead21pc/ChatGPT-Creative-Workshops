#requires -Version 7.0
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/promote-runtime.ps1"
$fixture = [IO.Path]::GetFullPath((Join-Path $env:TEMP ('revamp-promotion-tests-' + [guid]::NewGuid().ToString('N'))))
$null = New-Item -ItemType Directory -Path $fixture
$passed = 0

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
function Refuses([scriptblock] $Action, [string] $Expected) {
    try { & $Action } catch {
        Assert ($_.Exception.Message -like "*$Expected*") "Sai lỗi: $($_.Exception.Message)"
        return
    }
    throw "Đáng lẽ phải từ chối: $Expected"
}
function New-Fixture([string] $Name, [string] $Payload = 'new') {
    $path = Join-Path $fixture $Name
    $null = New-Item -ItemType Directory -Path $path
    foreach ($name in @('RevampNext.App.exe', 'RevampNext.App.dll', 'RevampNext.Core.dll', 'RevampNext.App.deps.json', 'RevampNext.App.runtimeconfig.json')) {
        Set-Content -LiteralPath (Join-Path $path $name) -Value $Payload
    }
    Copy-Item -LiteralPath (Join-Path $SourceRoot 'src/RevampNext.Core/SemanticPackage') -Destination $path -Recurse
    [ordered]@{
        gitCommit = 'a' * 40; workingTreeDirty = $true; sourceStateDigest = 'b' * 64
        builtAtUtc = [DateTime]::UtcNow.ToString('o'); configuration = 'Release'
        candidateDigest = Get-TreeDigest $path; verifiedAtUtc = [DateTime]::UtcNow.ToString('o')
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $path 'version.json')
    return $path
}
function Case([string] $Name, [scriptblock] $Body) {
    & $Body
    $script:passed++
    Write-Host "PASS $Name"
}

try {
    Case 'A: thiếu exe' {
        $c = New-Fixture 'missing-exe'
        Remove-Item -LiteralPath (Join-Path $c 'RevampNext.App.exe')
        Refuses { Promote-Candidate $c (Join-Path $fixture 'runtime-a') } 'thiếu file: RevampNext.App.exe'
    }
    Case 'B: thiếu metadata' {
        $c = New-Fixture 'missing-version'
        Remove-Item -LiteralPath (Join-Path $c 'version.json')
        Refuses { Promote-Candidate $c (Join-Path $fixture 'runtime-b') } 'thiếu file: version.json'
    }
    Case 'C: process đang chạy' {
        function script:Get-Process { param($Name, $ErrorAction) [pscustomobject]@{ Id = 123 } }
        try { Refuses { Assert-AppClosed } 'đang chạy' }
        finally { Remove-Item Function:Get-Process }
    }
    $candidate = New-Fixture 'candidate'
    $runtime = Join-Path $fixture 'runtime'
    Case 'D: thay toàn bộ publish unit, giữ previous' {
        $old = New-Fixture 'old' 'old'
        $null = New-Item -ItemType Directory -Path $runtime
        Move-Item -LiteralPath $old -Destination (Join-Path $runtime 'current')
        Promote-Candidate $candidate $runtime
        Assert ((Get-TreeDigest $candidate) -eq (Get-TreeDigest (Join-Path $runtime 'current'))) 'Current sai payload/metadata.'
        Assert ((Get-Content -LiteralPath (Join-Path $runtime 'previous/RevampNext.Core.dll') -Raw).Trim() -eq 'old') 'Mất previous.'
    }
    Case 'E1: copy thất bại giữ nguyên current' {
        $before = Get-TreeDigest (Join-Path $runtime 'current')
        function script:Copy-Item {
            param([Parameter(ValueFromPipeline)]$InputObject, $Destination, [switch]$Recurse, [switch]$Force)
            process { Set-Content -LiteralPath (Join-Path $Destination 'partial') -Value 'partial'; throw 'copy fault' }
        }
        try { Refuses { Promote-Candidate $candidate $runtime } 'copy fault' }
        finally { Remove-Item Function:Copy-Item }
        Assert ($before -eq (Get-TreeDigest (Join-Path $runtime 'current'))) 'Current bị đổi sau copy lỗi.'
    }
    Case 'E2: swap thất bại khôi phục current' {
        $before = Get-TreeDigest (Join-Path $runtime 'current')
        function script:Move-Item {
            param($LiteralPath, $Destination)
            if ((Split-Path $LiteralPath -Leaf) -eq 'staging') { throw 'swap fault' }
            Microsoft.PowerShell.Management\Move-Item -LiteralPath $LiteralPath -Destination $Destination
        }
        try { Refuses { Promote-Candidate $candidate $runtime } 'swap fault' }
        finally { Remove-Item Function:Move-Item }
        Assert ($before -eq (Get-TreeDigest (Join-Path $runtime 'current'))) 'Rollback sai payload.'
    }
    Case 'F: source khác official báo mismatch' {
        Assert ((Get-RuntimeStatus $runtime).comparison -eq 'SOURCE != OFFICIAL') 'Status không phát hiện khác source.'
    }
    Case 'G: metadata đọc lại từ disk' {
        $read = Assert-Candidate (Join-Path $runtime 'current') -RequireVerified
        Assert ($read.gitCommit -eq ('a' * 40) -and $read.workingTreeDirty) 'Metadata mất sau đọc lại.'
    }
    Case 'H: dirty source được ghi đúng; hash theo bytes' {
        $state = Get-SourceState
        $status = @(& git -C $SourceRoot status --porcelain --untracked-files=normal)
        Assert ($state.workingTreeDirty -eq ($status.Count -gt 0)) 'Dirty bị báo sai.'
        $path = Join-Path $SourceRoot ('tools/.provenance-test-' + [guid]::NewGuid().ToString('N'))
        try {
            Set-Content -LiteralPath $path -Value 'changed source'
            Assert ((Get-SourceState).sourceStateDigest -ne $state.sourceStateDigest) 'Source mới không đổi digest.'
        } finally { Remove-Item -LiteralPath $path }
        Assert ((Get-SourceState).sourceStateDigest -eq $state.sourceStateDigest) 'Digest không lặp lại.'
    }
    Case 'I: chưa verify bị từ chối; status không promote' {
        $c = New-Fixture 'unverified'
        $v = Get-Content -LiteralPath (Join-Path $c 'version.json') -Raw | ConvertFrom-Json
        $v.verifiedAtUtc = $null
        $v | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $c 'version.json')
        $before = Get-TreeDigest (Join-Path $runtime 'current')
        Refuses { Promote-Candidate $c $runtime } 'chưa được verify'
        $null = Get-RuntimeStatus $runtime
        Assert ($before -eq (Get-TreeDigest (Join-Path $runtime 'current'))) 'Status thay current.'
        # Kiểm tra dispatch Build/Verify không gọi Promote-Candidate.
        $tokens = $null; $errors = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'promote-runtime.ps1'), [ref]$tokens, [ref]$errors)
        Assert ($errors.Count -eq 0) 'Script parse lỗi.'
        $publish = $ast.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Publish-Candidate' }, $true)[0]
        Assert ($publish.Body.Extent.Text -notmatch 'Promote-Candidate') 'Build tự promote.'
    }
    Case 'J: payload bị sửa sau verify' {
        $c = New-Fixture 'tampered'
        Set-Content -LiteralPath (Join-Path $c 'RevampNext.Core.dll') -Value 'tampered'
        Refuses { Promote-Candidate $c $runtime } 'Digest candidate không khớp'
    }
    Case 'K: runtime trong repo bị từ chối' {
        Refuses { Promote-Candidate $candidate (Join-Path $SourceRoot 'artifacts/not-official') } 'ngoài repository'
    }
    Case 'L: thiếu dependency' {
        $c = New-Fixture 'missing-core'
        Remove-Item -LiteralPath (Join-Path $c 'RevampNext.Core.dll')
        Refuses { Promote-Candidate $c $runtime } 'thiếu file: RevampNext.Core.dll'
    }
    Case 'M: semantic package sai hash dù payload digest được cập nhật' {
        $c = New-Fixture 'bad-package'
        Set-Content -LiteralPath (Join-Path $c 'SemanticPackage/SKILL.md') -Value 'broken'
        $v = Get-Content -LiteralPath (Join-Path $c 'version.json') -Raw | ConvertFrom-Json
        $v.candidateDigest = Get-TreeDigest $c @('version.json')
        $v | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $c 'version.json')
        Refuses { Promote-Candidate $c $runtime } 'Semantic package thiếu hoặc sai hash'
    }
    Write-Host "Promotion tests: $passed/14 PASS"
} finally {
    # Chỉ xóa fixture tuyệt đối do chính lần chạy này tạo dưới TEMP.
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
    if (-not $fixture.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        (Split-Path $fixture -Leaf) -notlike 'revamp-promotion-tests-*') { throw 'Fixture cleanup vượt phạm vi.' }
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
