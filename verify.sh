#!/usr/bin/env bash
# 一键验证入口（Windows 用 verify.ps1）：装好 .NET 8 SDK 后执行一条命令，跑完本包全部可执行验证并把证据落到 verify-out/。
#
# 用法：
#   bash verify.sh                 # 全部验证项（含双平台四目标出包）
#   bash verify.sh exec            # 只跑执行驱动冒烟（根进程派生执行子进程）
#
# 执行顺序按依赖排列：先编译 → 再四目标出包 → 最后跑依赖产物的核对（产物声明与契约用例要读四目标产物）。
#
# 产出（verify-out/ 下）：
#   01-build.txt            整工程 Release 编译原文与退出码
#   02-<指令>.txt           执行驱动每条指令的根进程与子进程原文（含退出码）
#   03-edit.txt / 04-play.txt / 05-ui.txt / 06-contracts.txt   四个自检程序的原文
#   07-artifact.txt         产物集成声明核对
#   08-build-platforms.txt  四目标双平台构建与产物核对（需要 DOTNET_ROOT 指向 .NET 8 SDK）
set -u
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
OUT="$ROOT/verify-out"
mkdir -p "$OUT"
ONLY="${1:-all}"
FAILED=0

require_dotnet() {
  if ! command -v dotnet >/dev/null 2>&1; then
    echo "未找到 dotnet：请先安装 .NET 8 SDK 并加入 PATH（或设置 DOTNET_ROOT）" >&2
    exit 2
  fi
  echo "dotnet：$(dotnet --version)"
}

run() { # run <日志名> <命令...>
  local log="$OUT/$1"; shift
  echo "== $log"
  { echo "\$ $*"; "$@"; echo "退出码：$?"; } > "$log" 2>&1
  tail -3 "$log"
  grep -q "退出码：0$" "$log" || FAILED=1
}

# 产物核对对象：本次构建产出的一份真实产物（优先 win-x64，缺失时取第一个产出的目标）。
# 开发机的中间目录不带产物声明，不能充当交付产物。
resolve_artifact_dir() {
  ARTIFACT_DIR="$ROOT/build-out/win-x64/app"
  [ -d "$ARTIFACT_DIR" ] || ARTIFACT_DIR="$(ls -d "$ROOT"/build-out/*/app 2>/dev/null | head -1)"
}

require_dotnet

# ---------------------------------------------------------------- 1 整工程编译
if [ "$ONLY" = "all" ] || [ "$ONLY" = "build" ]; then
  { echo "\$ dotnet build src/VpProj.sln -c Release"; dotnet build "$ROOT/src/VpProj.sln" -c Release; echo "退出码：$?"; } > "$OUT/01-build.txt" 2>&1
  grep -q "退出码：0$" "$OUT/01-build.txt" || FAILED=1
  tail -5 "$OUT/01-build.txt"
fi

# ---------------------------------------------------------------- 2 双平台四目标出包
# 必须排在任何依赖产物的核对之前：产物声明核对与契约用例都要读四目标产物。
if [ "$ONLY" = "all" ] || [ "$ONLY" = "platforms" ]; then
  run 08-build-platforms.txt bash "$ROOT/build_platforms.sh"
fi

# ---------------------------------------------------------------- 3 执行驱动冒烟
APP_DLL="$ROOT/src/VpProj.App/bin/Release/net8.0/VpProj.App.dll"
if [ "$ONLY" = "all" ] || [ "$ONLY" = "exec" ]; then
  resolve_artifact_dir
  for style in rehearse capability present-shape skeleton artifact-check; do
    log="$OUT/02-$style.txt"
    if [ "$style" = "artifact-check" ]; then
      if [ -z "${ARTIFACT_DIR:-}" ] || [ ! -d "$ARTIFACT_DIR" ]; then
        { echo "缺口：build-out 下没有构建产物，先执行 bash build_platforms.sh"; echo "退出码：1"; } > "$log"
        FAILED=1
        tail -2 "$log"
        continue
      fi
      {
        echo "\$ dotnet $ARTIFACT_DIR/VpProj.App.dll --exec=$style --out=$OUT/exec/$style"
        ( cd "$ARTIFACT_DIR" && VP_BUILD_OUT="$ROOT/build-out" dotnet "$ARTIFACT_DIR/VpProj.App.dll" \
            --exec="$style" --out="$OUT/exec/$style" )
        echo "退出码：$?"
      } > "$log" 2>&1
    else
      {
        echo "\$ dotnet $APP_DLL --exec=$style --out=$OUT/exec/$style"
        dotnet "$APP_DLL" --exec="$style" --out="$OUT/exec/$style" \
          --payload=$'VP Proj 交付示例\n幻灯片编辑与播放软件\n\n编辑\n新建、删页、排序、复制页\n文本与图形编辑\n版式与主题\n\n放映\n全屏放映与翻页\n切换效果与讲者视图\n\n文件\n.pptx 打开与保存\n与 PowerPoint 互开'
        echo "退出码：$?"
      } > "$log" 2>&1
    fi
    grep -q "退出码：0$" "$log" || FAILED=1
    tail -4 "$log"
  done
fi

# ---------------------------------------------------------------- 4 自检与产物声明核对
if [ "$ONLY" = "all" ] || [ "$ONLY" = "suites" ]; then
  run 03-edit.txt dotnet run --project "$ROOT/src/VpProj.Edit.Tests" -c Release -- "$OUT/selfcheck/edit"
  run 04-play.txt dotnet run --project "$ROOT/src/VpProj.Play.Tests" -c Release -- "$OUT/selfcheck/play"
  run 05-ui.txt dotnet run --project "$ROOT/src/VpProj.Ui.Verify" -c Release -- "$OUT/selfcheck/ui"
  # 契约用例里有一条读四目标产物声明：把构建根交给它，缺产物时如实报缺。
  VP_BUILD_OUT="$ROOT/build-out" run 06-contracts.txt dotnet run --project "$ROOT/src/VpProj.Contracts.Tests" -c Release -- "$OUT/selfcheck/contracts"
  resolve_artifact_dir
  if [ -z "${ARTIFACT_DIR:-}" ] || [ ! -d "$ARTIFACT_DIR" ]; then
    echo "缺口：build-out 下没有构建产物，先执行 bash build_platforms.sh；不拿开发机中间目录充当交付产物。" >&2
    FAILED=1
  else
    run 07-artifact.txt env VP_BUILD_OUT="$ROOT/build-out" \
      bash -c "cd \"$ARTIFACT_DIR\" && dotnet \"$ARTIFACT_DIR/VpProj.App.dll\" --artifact-check=\"$OUT/selfcheck/artifact\""
  fi
fi

echo
if [ "$FAILED" -eq 0 ]; then echo "全部验证项通过，证据在 $OUT"; else echo "有验证项未通过，见 $OUT 下对应日志"; fi
exit "$FAILED"