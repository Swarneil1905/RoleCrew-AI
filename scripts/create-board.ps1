# Creates the "RoleCrew AI MVP" GitHub Project board and adds every open issue to it.
# Run once from the repo root in PowerShell:  ./scripts/create-board.ps1
# Needs the GitHub CLI (gh) signed in with the project scope.

$ErrorActionPreference = "Stop"
$owner = "Swarneil1905"
$repo  = "Swarneil1905/RoleCrew-AI"

gh auth refresh -h github.com -s project

$project = gh project create --owner $owner --title "RoleCrew AI MVP" --format json | ConvertFrom-Json
Write-Host "Created project #$($project.number): $($project.url)"

gh project link $project.number --owner $owner --repo $repo

$issues = gh issue list -R $repo --state open --limit 200 --json number,url | ConvertFrom-Json
$issues = $issues | Sort-Object number
foreach ($i in $issues) {
    gh project item-add $project.number --owner $owner --url $i.url | Out-Null
    Write-Host "Added #$($i.number)"
}

Write-Host ""
Write-Host "Done. Open $($project.url) and, in the board view, group by Milestone to see the phases."
