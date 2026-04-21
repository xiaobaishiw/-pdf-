# 工作区空间优化实施计划

> **给代理执行者：** 必须使用 `superpowers:subagent-driven-development`（推荐）或 `superpowers:executing-plans` 来逐项执行本计划。步骤使用 `- [ ]` 复选框格式跟踪。

**目标：** 在不影响 `InkboardPdfStudio` 现有功能、源码和运行资源的前提下，压缩历史备份并清理可重建的构建产物，降低工作区占用空间与文件噪音。

**架构：** 本次优化只触碰两类对象：一类是可由后续构建自动重建的输出目录，另一类是位于 `backups` 下的历史备份目录。处理顺序固定为“先归档、后删除、再复核”，并通过根目录 `.gitignore` 防止这些生成目录再次污染工作区。

**技术栈：** PowerShell 文件系统命令、`Compress-Archive`、WPF/.NET 工作区目录结构、根目录 `.gitignore`

---

## 文件结构与职责

- 修改：`C:\Users\Administrator\Documents\New project\.gitignore`
  - 负责忽略构建产物、临时目录和运行时输出，减少后续空间膨胀与目录噪音
- 创建：`C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-beta-0.1-20260418-122956.zip`
  - 归档现有 `InkboardPdfStudio-beta-0.1-20260418-122956` 备份目录
- 创建：`C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-pre-multidoc-20260418-124049.zip`
  - 归档现有 `InkboardPdfStudio-pre-multidoc-20260418-124049` 备份目录
- 删除：`C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin`
  - 删除可重建的编译输出
- 删除：`C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\obj`
  - 删除可重建的中间编译输出
- 删除：`C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\artifacts`
  - 删除临时构建产物
- 删除：`C:\Users\Administrator\Documents\New project\buildtmp`
  - 删除临时构建目录
- 删除：`C:\Users\Administrator\Documents\New project\_buildtemp`
  - 删除临时构建目录
- 删除：`C:\Users\Administrator\Documents\New project\obj`
  - 删除根目录临时构建目录
- 删除：`C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-beta-0.1-20260418-122956`
  - 在 zip 创建成功后删除原始备份目录
- 删除：`C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-pre-multidoc-20260418-124049`
  - 在 zip 创建成功后删除原始备份目录

### 任务 1：建立忽略规则

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\.gitignore`

- [ ] **步骤 1：写入根目录 `.gitignore`**

```gitignore
bin/
obj/
buildtmp/
_buildtemp/
artifacts/
src/**/bin/
src/**/obj/
src/**/artifacts/
```

- [ ] **步骤 2：检查忽略规则已写入**

运行：

```powershell
Get-Content 'C:\Users\Administrator\Documents\New project\.gitignore'
```

预期：
- 输出包含 `bin/`
- 输出包含 `obj/`
- 输出包含 `buildtmp/`
- 输出包含 `_buildtemp/`
- 输出包含 `artifacts/`

### 任务 2：压缩历史备份

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-beta-0.1-20260418-122956.zip`
- Create: `C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-pre-multidoc-20260418-124049.zip`

- [ ] **步骤 1：列出待归档备份目录和目标压缩包**

运行：

```powershell
$backupRoot = 'C:\Users\Administrator\Documents\New project\backups'
Get-ChildItem $backupRoot -Directory | Select-Object Name, FullName
```

预期：
- 输出包含 `InkboardPdfStudio-beta-0.1-20260418-122956`
- 输出包含 `InkboardPdfStudio-pre-multidoc-20260418-124049`

- [ ] **步骤 2：为每个备份目录生成 zip 压缩包**

运行：

```powershell
$backupRoot = 'C:\Users\Administrator\Documents\New project\backups'
$targets = @(
    'InkboardPdfStudio-beta-0.1-20260418-122956',
    'InkboardPdfStudio-pre-multidoc-20260418-124049'
)

foreach ($name in $targets) {
    $source = Join-Path $backupRoot $name
    $zip = Join-Path $backupRoot ($name + '.zip')

    if (Test-Path $zip) {
        Remove-Item -LiteralPath $zip -Force
    }

    Compress-Archive -LiteralPath $source -DestinationPath $zip -CompressionLevel Optimal
}
```

预期：
- `backups` 下生成两个 `.zip` 文件
- 命令无报错结束

- [ ] **步骤 3：验证压缩包存在且大小大于 0**

运行：

```powershell
Get-ChildItem 'C:\Users\Administrator\Documents\New project\backups' -Filter *.zip |
    Select-Object Name, @{Name='SizeMB';Expression={[math]::Round($_.Length / 1MB, 2)}}
```

预期：
- 输出包含两个 zip 文件
- 每个 `SizeMB` 都大于 `0`

### 任务 3：删除已完成归档的原始备份目录

**Files:**
- Delete: `C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-beta-0.1-20260418-122956`
- Delete: `C:\Users\Administrator\Documents\New project\backups\InkboardPdfStudio-pre-multidoc-20260418-124049`

- [ ] **步骤 1：再次确认 zip 文件完整存在**

运行：

```powershell
$backupRoot = 'C:\Users\Administrator\Documents\New project\backups'
$archives = @(
    'InkboardPdfStudio-beta-0.1-20260418-122956.zip',
    'InkboardPdfStudio-pre-multidoc-20260418-124049.zip'
)

foreach ($archive in $archives) {
    $path = Join-Path $backupRoot $archive
    $item = Get-Item -LiteralPath $path
    [pscustomobject]@{
        Name = $item.Name
        SizeMB = [math]::Round($item.Length / 1MB, 2)
    }
}
```

预期：
- 两个 zip 都能被 `Get-Item` 成功读取
- `SizeMB` 全部大于 `0`

- [ ] **步骤 2：删除原始备份目录**

运行：

```powershell
$backupRoot = 'C:\Users\Administrator\Documents\New project\backups'
$folders = @(
    'InkboardPdfStudio-beta-0.1-20260418-122956',
    'InkboardPdfStudio-pre-multidoc-20260418-124049'
)

foreach ($folder in $folders) {
    $path = Join-Path $backupRoot $folder
    if (Test-Path $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
```

预期：
- 原始备份目录被删除
- zip 文件仍保留

- [ ] **步骤 3：确认 `backups` 目录只剩压缩包**

运行：

```powershell
Get-ChildItem 'C:\Users\Administrator\Documents\New project\backups' -Force |
    Select-Object Name, Mode
```

预期：
- 输出仅包含两个 `.zip`
- 不再包含同名目录

### 任务 4：删除可重建构建产物目录

**Files:**
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\obj`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\artifacts`
- Delete: `C:\Users\Administrator\Documents\New project\buildtmp`
- Delete: `C:\Users\Administrator\Documents\New project\_buildtemp`
- Delete: `C:\Users\Administrator\Documents\New project\obj`

- [ ] **步骤 1：删除批准范围内的生成目录**

运行：

```powershell
$targets = @(
    'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin',
    'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\obj',
    'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\artifacts',
    'C:\Users\Administrator\Documents\New project\buildtmp',
    'C:\Users\Administrator\Documents\New project\_buildtemp',
    'C:\Users\Administrator\Documents\New project\obj'
)

foreach ($path in $targets) {
    if (Test-Path $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
```

预期：
- 所有目标目录删除成功
- 命令无越界路径操作

- [ ] **步骤 2：验证这些目录均已移除**

运行：

```powershell
$targets = @(
    'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin',
    'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\obj',
    'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\artifacts',
    'C:\Users\Administrator\Documents\New project\buildtmp',
    'C:\Users\Administrator\Documents\New project\_buildtemp',
    'C:\Users\Administrator\Documents\New project\obj'
)

foreach ($path in $targets) {
    [pscustomobject]@{
        Path = $path
        Exists = Test-Path $path
    }
}
```

预期：
- 每一项 `Exists` 都是 `False`

### 任务 5：复核清理结果并统计释放空间

**Files:**
- Test: `C:\Users\Administrator\Documents\New project\backups`
- Test: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio`
- Test: `C:\Users\Administrator\Documents\New project\.gitignore`

- [ ] **步骤 1：重新统计关键目录体积**

运行：

```powershell
$targets = @(
    'src/InkboardPdfStudio/bin',
    'src/InkboardPdfStudio/obj',
    'src/InkboardPdfStudio/artifacts',
    'buildtmp',
    '_buildtemp',
    'backups',
    'obj'
)

$rows = foreach ($path in $targets) {
    if (Test-Path $path) {
        $files = Get-ChildItem $path -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { -not $_.PSIsContainer }
        $size = ($files | Measure-Object -Property Length -Sum).Sum
        [pscustomobject]@{
            Path = $path
            SizeMB = [math]::Round(($size / 1MB), 2)
            FileCount = $files.Count
        }
    }
}

$rows | Sort-Object SizeMB -Descending
```

预期：
- `backups` 仍存在，但体积小于清理前目录版备份体积总和
- 其余构建目录不再出现在结果中

- [ ] **步骤 2：查看最终工作区顶层结构**

运行：

```powershell
Get-ChildItem 'C:\Users\Administrator\Documents\New project' -Force |
    Select-Object Name, Mode
```

预期：
- 源码与文档目录仍在
- `backups` 仍在
- 已批准删除的临时目录不再出现

- [ ] **步骤 3：记录结果并说明未执行 git 提交的原因**

运行：

```powershell
$gitCandidates = @(
    'C:\Program Files\Git\cmd\git.exe',
    'C:\Program Files\Git\bin\git.exe',
    'C:\Program Files (x86)\Git\cmd\git.exe'
)

foreach ($candidate in $gitCandidates) {
    [pscustomobject]@{
        Path = $candidate
        Exists = Test-Path $candidate
    }
}
```

预期：
- 若全部 `Exists = False`，在收尾说明中明确“当前环境未发现可用 git，未执行提交”
- 若存在可用 git，则后续可补做提交
