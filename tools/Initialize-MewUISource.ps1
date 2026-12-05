# SPDX-License-Identifier: MIT
param()
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repo 'dependency/MewUI'
$revision = '84dd74c88e752b26177da6c402baeb55a668c575'
$remote = 'https://github.com/aprillz/MewUI.git'
if (!(Test-Path -LiteralPath $source)) {
    New-Item -ItemType Directory -Path $source -Force | Out-Null
    & git -C $source init --quiet
    if ($LASTEXITCODE) { throw 'Cannot initialize the MewUI source directory.' }
    & git -C $source remote add origin $remote
    if ($LASTEXITCODE) { throw 'Cannot configure the MewUI remote.' }
}
$origin = & git -C $source remote get-url origin
if ($LASTEXITCODE -or $origin -ne $remote) { throw "Expected $remote in $source." }
$head = & git -C $source rev-parse --verify --quiet HEAD
if (!$head) {
    & git -C $source fetch --depth 1 origin $revision
    if ($LASTEXITCODE) { throw 'Cannot fetch the pinned MewUI source.' }
    & git -C $source checkout --quiet --detach $revision
    if ($LASTEXITCODE) { throw 'Cannot check out the pinned MewUI source.' }
    $head = & git -C $source rev-parse HEAD
}
if ($head -ne $revision) { throw "MewUI is at $head. The trial requires $revision." }
$changes = & git -C $source status --porcelain
if ($LASTEXITCODE -or $changes) { throw "Expected a clean pinned MewUI source tree in $source." }
