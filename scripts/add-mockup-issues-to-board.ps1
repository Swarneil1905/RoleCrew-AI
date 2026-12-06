# Adds every open issue labeled ui:match-mockup to the "RoleCrew AI MVP" project board.
# Needs the GitHub CLI (gh) signed in with the project scope. Safe to run again: gh skips items already on the board.
$ErrorActionPreference = 'Stop'
$owner = 'Swarneil1905'
$repo = 'Swarneil1905/RoleCrew-AI'

gh auth refresh -h github.com -s project

$project = (gh project list --owner $owner --format json | ConvertFrom-Json).projects |
    Where-Object { $_.title -eq 'RoleCrew AI MVP' } | Select-Object -First 1
if (-not $project) { throw "No project named 'RoleCrew AI MVP' under $owner. Run scripts/create-board.ps1 first." }

$issues = gh issue list --repo $repo --label 'ui:match-mockup' --state open --limit 100 --json number,url,title | ConvertFrom-Json
foreach ($i in ($issues | Sort-Object number)) {
    gh project item-add $project.number --owner $owner --url $i.url | Out-Null
    Write-Host "Added #$($i.number) $($i.title)"
}
Write-Host "Done: $($issues.Count) issues on $($project.url)"
