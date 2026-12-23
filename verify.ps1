<#
 一键验证入口（Windows）：装好 .NET 8 SDK 后在 PowerShell 中执行
   powershell -ExecutionPolicy Bypass -File verify.ps1
 证据落到 verify-out\，与 bash verify.sh 同一套日志名与内容。

 执行顺序按依赖排列：先编译 → 再四目标出包 → 最后跑依赖产物的核对（产物声明与契约用例要读四目标产物）。
 四目标出包在 Windows 上同样产出全部四个目标（win-x64、win-arm64、linux-x64、linux-arm64）：
 Linux 目标由 SDK 交叉发布（首次需要联网下载 Linux 运行时包），产物需拷到 Linux 桌面上运行。
#>
# 原生命令（dotnet、bash）会向 stderr 写普通进度信息；按 Stop 处理会把它当成终止错误中断整套验证。
$ErrorActionPreference = "Continue"
# 子进程（dotnet、bash、python）输出 UTF-8；PowerShell 5.1 默认按系统 ANSI 代码页解码，
# 中文会被解成另一串汉字（如「版」→「鐗」）再写进日志，日志虽是合法 UTF-8 却不可读。
# 必须在捕获侧按 UTF-8 解码；写出侧由 Out-File -Encoding UTF8 负责。
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
$OutputEncoding = New-Object System.Text.UTF8Encoding $false
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $root "verify-out"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$failed = 0

function Invoke-Logged($name, [scriptblock]$block) {
  $log = Join-Path $out $name
  # 直接调用脚本块并把全部输出流写入日志：原写法 `& { $block } *> $log` 只把脚本块文本重定向进文件，
  # 命令从未执行，$LASTEXITCODE 恒为空，整套验证因此“全部跳过”却不报错。
  # 日志按 UTF-8 写出：PowerShell 5.1 的默认编码是系统 ANSI，中文日志在别处打开会成乱码。
  $global:LASTEXITCODE = 0
  & $block 2>&1 | Out-File -FilePath $log -Encoding UTF8
  $code = $LASTEXITCODE
  Add-Content $log ("退出码：" + $code) -Encoding UTF8
  if ($code -ne 0) { $script:failed = 1 }
  Get-Content $log -Tail 3
}

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue)
if (-not $dotnet) { Write-Error "未找到 dotnet：请先安装 .NET 8 SDK"; exit 2 }

# 1 整工程编译
Invoke-Logged "01-build.txt" { dotnet build (Join-Path $root "src\VpProj.sln") -c Release }

# 2 四目标出包（依赖产物的核对其后执行）
Invoke-Logged "08-build-platforms.txt" {
  # 必须用 Git for Windows 的 bash：PATH 里靠前的 System32\bash.exe 是 WSL 启动器，
  # 它会把 Windows 路径里的反斜杠吃掉，并且看不到与 Git 配套的 python 等工具。
  # 按 安装位置注册表 → 标准安装目录 → PATH 中非 WSL 的 bash 的顺序查找
  $candidates = @()
  $reg = Get-ItemProperty "HKLM:\SOFTWARE\GitForWindows" -ErrorAction SilentlyContinue
  if ($reg) { $candidates += (Join-Path $reg.InstallPath "bin\bash.exe") }
  $candidates += @((Join-Path $env:ProgramFiles "Git\bin\bash.exe"), (Join-Path ${env:ProgramFiles(x86)} "Git\bin\bash.exe"),
                   (Join-Path $env:LOCALAPPDATA "Programs\Git\bin\bash.exe"))
  $gitBash = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
  if (-not $gitBash) {
    $gitBash = Get-Command bash.exe -All -ErrorAction SilentlyContinue |
      Where-Object { $_.Source -notmatch '\\System32\\|WindowsApps\\' } | Select-Object -First 1 -ExpandProperty Source
  }
  if ($gitBash) {
    # 脚本路径转成正斜杠形式，bash 才能正确识别
    $script = ($root -replace '\\', '/') + '/build_platforms.sh'
    & $gitBash $script win-x64 win-arm64 linux-x64 linux-arm64
  } else { Write-Error "未找到 Git for Windows 的 bash：请安装 Git for Windows 后复跑本项"; exit 2 }
}

# 3 执行驱动冒烟（产物核对以本次出包的 win-x64 产物为对象）
$app = Join-Path $root "src\VpProj.App\bin\Release\net8.0\VpProj.App.dll"
$artifactDir = Join-Path $root "build-out\win-x64\app"
$artifactApp = Join-Path $artifactDir "VpProj.App.dll"
$payload = "VP Proj 交付示例`n幻灯片编辑与播放软件`n`n编辑`n新建、删页、排序、复制页`n文本与图形编辑`n版式与主题`n`n放映`n全屏放映与翻页`n切换效果与讲者视图`n`n文件`n.pptx 打开与保存`n与 PowerPoint 互开"
foreach ($style in @("rehearse","capability","present-shape","skeleton","artifact-check")) {
  $target = Join-Path $out ("exec\" + $style)
  $log = "02-" + $style + ".txt"
  if ($style -eq "artifact-check") {
    if (Test-Path $artifactApp) {
      $env:VP_BUILD_OUT = Join-Path $root "build-out"
      Push-Location $artifactDir
      try { Invoke-Logged $log { dotnet $artifactApp --exec=$style --out=$target } }
      finally { Pop-Location; Remove-Item Env:\VP_BUILD_OUT -ErrorAction SilentlyContinue }
    } else {
      Set-Content (Join-Path $out $log) "缺口：build-out 下没有 win-x64 产物，先执行 build_platforms.sh`n退出码：1"
      $failed = 1
    }
  } else {
    Invoke-Logged $log { dotnet $app --exec=$style --out=$target --payload=$payload }
  }
}

# 4 自检与产物声明核对
Invoke-Logged "03-edit.txt" { dotnet run --project (Join-Path $root "src\VpProj.Edit.Tests") -c Release -- (Join-Path $out "selfcheck\edit") }
Invoke-Logged "04-play.txt" { dotnet run --project (Join-Path $root "src\VpProj.Play.Tests") -c Release -- (Join-Path $out "selfcheck\play") }
Invoke-Logged "05-ui.txt" { dotnet run --project (Join-Path $root "src\VpProj.Ui.Verify") -c Release -- (Join-Path $out "selfcheck\ui") }
$env:VP_BUILD_OUT = Join-Path $root "build-out"
try { Invoke-Logged "06-contracts.txt" { dotnet run --project (Join-Path $root "src\VpProj.Contracts.Tests") -c Release -- (Join-Path $out "selfcheck\contracts") } }
finally { Remove-Item Env:\VP_BUILD_OUT -ErrorAction SilentlyContinue }

if (Test-Path $artifactApp) {
  $env:VP_BUILD_OUT = Join-Path $root "build-out"
  Push-Location $artifactDir
  try { Invoke-Logged "07-artifact.txt" { dotnet $artifactApp ("--artifact-check=" + (Join-Path $out "selfcheck\artifact")) } }
  finally { Pop-Location; Remove-Item Env:\VP_BUILD_OUT -ErrorAction SilentlyContinue }
} else {
  Set-Content (Join-Path $out "07-artifact.txt") "缺口：build-out 下没有 win-x64 产物，先执行 build_platforms.sh`n退出码：1"
  $failed = 1
}

if ($failed -eq 0) { Write-Host "全部验证项通过，证据在 $out" } else { Write-Host "有验证项未通过，见 $out 下对应日志" }
exit $failed