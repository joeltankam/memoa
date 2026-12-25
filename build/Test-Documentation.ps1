Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Use the Git index for exact path casing, even on a case-insensitive filesystem.
$Root = Split-Path -Parent $PSScriptRoot
$Paths = @(git -C $Root ls-files)
if ($LASTEXITCODE -ne 0) {
    throw 'Unable to list tracked files.'
}

$Tracked = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$Guides = @{}
$Problems = [System.Collections.Generic.List[string]]::new()
foreach ($Path in $Paths) {
    [void]$Tracked.Add($Path)
    if ($Path -match '^(README|CHANGELOG|CONTRIBUTING|docs/.+|deploy/demo/README)\.md$') {
        $Markdown = Get-Content -LiteralPath (Join-Path $Root $Path) -Encoding UTF8 -Raw
        foreach ($Block in [regex]::Matches($Markdown, '(?ms)^```json\r?\n(.*?)^```\s*$')) {
            try {
                $null = ConvertFrom-Json -InputObject $Block.Groups[1].Value
            } catch {
                $Problems.Add("$Path has invalid JSON: $($_.Exception.Message)")
            }
        }
        $Guides[$Path] = $Markdown -replace '(?ms)^```[^\n]*\n.*?^```\s*$', ''
    }
}

$Headings = @{}
foreach ($Path in $Guides.Keys) {
    if ($Guides[$Path] -notmatch '^# ' -or [regex]::Matches($Guides[$Path], '(?m)^# ').Count -ne 1) {
        $Problems.Add("$Path should start with a single level-one heading")
    }
    $Headings[$Path] = foreach ($Heading in [regex]::Matches($Guides[$Path], '(?m)^#{1,6} (.+)$')) {
        $Title = $Heading.Groups[1].Value.Trim().ToLowerInvariant()
        ($Title -replace '[^\p{L}\p{N} _-]', '') -replace ' ', '-'
    }
}

# Walk internal links from the repository entry point so orphaned pages also fail.
$Queue = [System.Collections.Generic.Queue[string]]::new()
$Queue.Enqueue('README.md')
$Visited = [System.Collections.Generic.HashSet[string]]::new()
$Count = 0
while ($Queue.Count -gt 0) {
    $Path = $Queue.Dequeue()
    if (!$Visited.Add($Path)) {
        continue
    }

    $Directory = Split-Path -Parent (Join-Path $Root $Path)
    $Links = [regex]::Matches($Guides[$Path], '(?m)(?:\]\(|^\[[^\]]+\]:\s+)([^\s)]+)')
    foreach ($Link in $Links) {
        $Url = $Link.Groups[1].Value
        if ($Url -match '^(https?://|mailto:)') {
            continue
        }

        $Count++
        $Parts = $Url.Split('#', 2)
        $Target = $Path
        if ($Parts[0]) {
            $FullPath = [IO.Path]::GetFullPath((Join-Path $Directory ([Uri]::UnescapeDataString($Parts[0]))))
            if (!$FullPath.StartsWith($Root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::Ordinal)) {
                $Problems.Add("$Path -> $Url (outside repository)")
                continue
            }
            $Target = $FullPath.Substring($Root.Length + 1).Replace('\', '/').TrimEnd('/')
        }

        if (!$Tracked.Contains($Target) -and !($Paths -clike "$Target/*")) {
            $Problems.Add("$Path -> $Url (missing or wrong case)")
            continue
        }
        if ($Guides.ContainsKey($Target)) {
            $Queue.Enqueue($Target)
            if ($Parts.Count -gt 1 -and $Headings[$Target] -cnotcontains [Uri]::UnescapeDataString($Parts[1])) {
                $Problems.Add("$Path -> $Url (missing heading)")
            }
        }
    }
}

foreach ($Path in $Guides.Keys) {
    if (!$Visited.Contains($Path)) {
        $Problems.Add("$Path is unreachable from README.md")
    }
}
if ($Problems.Count) {
    throw ($Problems -join [Environment]::NewLine)
}
Write-Output "Checked $Count local links across $($Visited.Count) Markdown files."
