# SPDX-License-Identifier: MIT
function Resolve-BuildDirectory([string]$Path) {
    $directory = Get-Item -LiteralPath $Path
    $fullPath = $directory.FullName
    # NuGet replaces files atomically. Use the target volume when an ancestor is a junction.
    while ($directory) {
        if ($directory.LinkType -in 'Junction', 'SymbolicLink') {
            $target = @($directory.Target)[0]
            if (-not [IO.Path]::IsPathRooted($target)) { $target = Join-Path $directory.Parent.FullName $target }
            $physical = Resolve-BuildDirectory $target
            $relative = $fullPath.Substring($directory.FullName.Length).TrimStart([char[]]@('\', '/'))
            if ($relative) { return Join-Path $physical $relative }
            return $physical
        }
        $directory = $directory.Parent
    }
    return $fullPath
}
