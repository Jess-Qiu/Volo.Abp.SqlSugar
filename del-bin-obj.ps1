```powershell
$ErrorActionPreference = 'Stop'
$root = (Get-Location).ProviderPath
$targetNames = @('bin', 'obj')

$toDelete = New-Object System.Collections.Generic.List[string]
$pending = New-Object System.Collections.Generic.Stack[string]
$pending.Push($root)

# 仅枚举根目录下的各级子目录，不删除根目录本身；不进入已匹配或符号链接/联接点目录
while ($pending.Count -gt 0) {
    $current = $pending.Pop()
    try {
        $subDirs = @(Get-ChildItem -LiteralPath $current -Directory -Force -ErrorAction Stop)
    }
    catch [System.UnauthorizedAccessException] {
        Write-Warning "权限不足，无法访问目录，已跳过：$current（$($_.Exception.Message)）"
        continue
    }
    catch {
        Write-Warning "无法访问目录，已跳过：$current（$($_.Exception.Message)）"
        continue
    }

    foreach ($dir in $subDirs) {
        if ($dir.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
            continue
        }
        if ($targetNames -contains $dir.Name) {
            $toDelete.Add($dir.FullName)
        }
        else {
            $pending.Push($dir.FullName)
        }
    }
}

if ($toDelete.Count -eq 0) {
    Write-Host "未发现需要删除的 bin 或 obj 目录。"
    return
}

foreach ($path in $toDelete) {
    try {
        if (-not [System.IO.Directory]::Exists($path)) {
            continue
        }
        Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Stop
        Write-Host "已删除：$path"
    }
    catch [System.UnauthorizedAccessException] {
        Write-Warning "权限不足，无法删除目录：$path（$($_.Exception.Message)）"
    }
    catch {
        Write-Warning "删除失败（可能存在文件占用、只读属性或权限限制）：$path（$($_.Exception.Message)）"
    }
}
```