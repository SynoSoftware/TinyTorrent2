# Fetches lib/TableView when it is missing, and stops a build that would use a
# table older than the pinned one. Git leaves the submodule where it was when a
# pull or a checkout moves the pin. A table ahead of the pin builds, because a
# table change is compiled before its commit is pinned.
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$table = Join-Path $PSScriptRoot 'TableView'
if (-not (Test-Path -LiteralPath (Join-Path $table 'src/TableView.csproj'))) {
    git -C $repository submodule update --init -- lib/TableView
    if ($LASTEXITCODE -ne 0) { throw 'Git could not fetch the pinned TableView copy into lib/TableView.' }
}
$pin = git -C $repository rev-parse ':lib/TableView'
if ($LASTEXITCODE -ne 0) { throw 'Git could not read the pinned TableView commit.' }
git -C $table merge-base --is-ancestor $pin HEAD
if ($LASTEXITCODE -ne 0) {
    throw "lib/TableView does not contain the pinned commit $pin. Run 'git submodule update lib/TableView', then build again."
}
