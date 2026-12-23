# -*- coding: utf-8 -*-
"""生成 VP Proj 交付整件的文档部分：交付使用说明（docx）与验证记录（md）。

正文只面向最终用户：安装、上手、功能对照、文件互操作、系统要求、已知边界与补齐办法。
验证记录按实际结论书写：已执行的项目给出实际数据，未执行的项目如实标注原因。
"""
import datetime
import os
import re
import sys

from docx import Document
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml.ns import qn
from docx.shared import Cm, Pt, RGBColor

FONT = "Microsoft YaHei"
BRAND = RGBColor(0x9F, 0x67, 0xD2)
INK = RGBColor(0x1F, 0x23, 0x29)
MUTED = RGBColor(0x59, 0x65, 0x79)


def _font(run, size=13, bold=False, color=INK):
    run.font.name = FONT
    run.font.size = Pt(size)
    run.font.bold = bold
    run.font.color.rgb = color
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = rpr.makeelement(qn("w:rFonts"), {})
        rpr.append(rfonts)
    for attr in ("w:ascii", "w:hAnsi", "w:eastAsia", "w:cs"):
        rfonts.set(qn(attr), FONT)


def para(doc, text, size=13, bold=False, color=INK, space_after=6, align=None, indent=None):
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(space_after)
    p.paragraph_format.line_spacing = 1.55 if size <= 13 else 1.35
    if align is not None:
        p.alignment = align
    if indent:
        p.paragraph_format.left_indent = Cm(indent)
    _font(p.add_run(text), size=size, bold=bold, color=color)
    return p


def heading(doc, text, level=1):
    size = 20 if level == 1 else 15 if level == 2 else 13
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(14 if level == 1 else 10)
    p.paragraph_format.space_after = Pt(6)
    _font(p.add_run(text), size=size, bold=True, color=BRAND if level <= 2 else INK)


def bullet(doc, text, size=13):
    p = doc.add_paragraph(style="List Bullet")
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.line_spacing = 1.5
    _font(p.add_run(text), size=size)


def table(doc, header, rows, widths=None, size=12):
    t = doc.add_table(rows=1, cols=len(header))
    t.style = "Table Grid"
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    for i, h in enumerate(header):
        cell = t.rows[0].cells[i]
        cell.text = ""
        _font(cell.paragraphs[0].add_run(h), size=size, bold=True)
    for row in rows:
        cells = t.add_row().cells
        for i, value in enumerate(row):
            cells[i].text = ""
            _font(cells[i].paragraphs[0].add_run(str(value)), size=size)
    if widths:
        for r in t.rows:
            for i, w in enumerate(widths):
                r.cells[i].width = Cm(w)
    doc.add_paragraph()
    return t


def read_text(path):
    with open(path, encoding="utf-8") as fh:
        return fh.read()


def build_manual(out_path, docs_dir):
    doc = Document()
    section = doc.sections[0]
    section.left_margin = section.right_margin = Cm(2.2)
    section.top_margin = section.bottom_margin = Cm(2.0)

    para(doc, "VP Proj 幻灯片编辑与播放软件", 22, True, BRAND, space_after=2, align=WD_ALIGN_PARAGRAPH.CENTER)
    para(doc, "交付使用说明", 16, True, INK, space_after=2, align=WD_ALIGN_PARAGRAPH.CENTER)
    para(doc, "版本 1.0.0　·　Windows 与 Linux　·　" + datetime.date.today().isoformat(), 12, False, MUTED,
         space_after=12, align=WD_ALIGN_PARAGRAPH.CENTER)

    heading(doc, "1　这套软件是什么")
    para(doc, "VP Proj 是幻灯片编辑与播放软件，操作方式与 Microsoft PowerPoint 对齐：菜单、快捷键、"
              "操作后的落点都与 PowerPoint 相同位置一致，熟悉 PowerPoint 的人不需要重新学习即可从新建文稿做到全屏放映。"
              "软件同时提供 Windows 与 Linux 两个平台的安装包，两端编辑与放映行为一致。")
    para(doc, "本说明讲三件事：装在哪里、怎么用、哪些边界要提前知道。")

    heading(doc, "2　安装与启动")
    table(doc, ["平台", "安装包", "安装步骤"], [
        ["Windows x64", "VP-Proj-1.0.0-windows-x64-setup.zip", "解压到任意目录（如 D:\\VP Proj），双击 VpProj.App.exe。"],
        ["Windows ARM64", "VP-Proj-1.0.0-windows-arm64-setup.zip", "同上，适用于骁龙等 ARM 架构的 Windows 设备。"],
        ["Linux x86-64", "VP-Proj-1.0.0-linux-x64.tar.gz", "解压后进入目录运行 ./vp-proj（或双击 vp-proj）；可选运行 ./install.sh 装进应用菜单。"],
        ["Linux ARM64", "VP-Proj-1.0.0-linux-arm64.tar.gz", "同上，适用于飞腾、鲲鹏、树莓派等 ARM64 设备。"],
    ], widths=[3.4, 6.2, 7.6])
    para(doc, "Windows 运行前提：安装包自带 .NET 运行时与中文字体，不需要另装 .NET，不需要联网，也不需要管理员权限；"
              "Windows 10 1809 及以上，x64 或 ARM64。", 13)
    para(doc, "Linux 运行前提：安装包自带 .NET 运行时与中文字体，不需要另装 .NET，也不需要联网。"
              "需要 x86-64 或 ARM64 的 Linux 桌面（glibc 2.23 及以上，如 Ubuntu 16.04+、Debian 9+、Fedora、openSUSE、统信 UOS、银河麒麟），"
              "图形会话为 X11，或 Wayland 下的 XWayland（主流桌面默认都带）；系统库只要求 libX11。", 13)
    para(doc, "Linux 安装步骤：", 13)
    para(doc, "　tar -xzf VP-Proj-1.0.0-linux-x64.tar.gz　　　　# 解压", 12, color=MUTED)
    para(doc, "　cd VP-Proj-1.0.0-linux-x64 && ./vp-proj　　　　# 直接运行；打开已有文稿：./vp-proj 文稿.pptx", 12, color=MUTED)
    para(doc, "　./install.sh　　　　　　　　　　　　　　　　　# 可选：装到 ~/.local/share/vp-proj，登记应用菜单与 .pptx 打开方式，不需要 root", 12, color=MUTED)
    para(doc, "Linux 上的可选增强（没有也能用）：装有 zenity 或 kdialog 时“打开 / 保存”用系统文件对话框，否则用内置文件对话框；"
              "显示 JPEG / GIF / BMP 图片用桌面自带的 gdk-pixbuf（PNG 不需要）；高分屏按桌面缩放设置自动缩放，也可用 VP_SCALE=1.5 ./vp-proj 手动指定。"
              "若提示“无法打开窗口：没有图形会话”，请在桌面环境的终端里启动。")

    heading(doc, "3　五分钟上手：从空稿到放映")
    para(doc, "界面布局与 PowerPoint 相同：顶部是快速访问工具栏（保存、撤销、恢复、从头放映）与功能区选项卡"
              "（文件 / 开始 / 插入 / 设计 / 切换 / 幻灯片放映 / 视图，选中对象时出现“形状格式”），左侧是幻灯片缩略图，"
              "中间是编辑画布，下方是备注栏与状态栏（页码、备注开关、视图切换、缩放）。")
    steps = [
        ("新建", "启动即是一页空标题稿，光标已在标题里，直接打字即可。“文件 › 新建”或 Ctrl+N 新建文稿；有未保存的更改时先询问是否保存。"),
        ("写标题", "单击占位符选中、双击进入编辑；选中后直接打字也会进入编辑。Esc 先退出文字编辑，再按一次取消选择。"),
        ("加页", "“开始 › 新建幻灯片”或 Ctrl+M新增一页，默认“标题和内容”版式；缩略图右键也能新建、复制、删除。"),
        ("写正文", "正文默认带项目符号；回车换段，Tab 降一级、Shift+Tab 升一级，最多 5 级；空段落上再按回车或退格可退出列表。"),
        ("设文字格式", "“开始 › 字体 / 段落”：字号、加粗、倾斜、下划线、字体颜色、项目符号、左中右对齐；也可用 Ctrl+B / I / U 等快捷键。"),
        ("配版式与主题", "“开始 › 版式”换版式；“设计 › 主题”换配色与字体（品牌紫 #9F67D2 是默认主题）；“设计 › 幻灯片大小”切换 16:9 / 4:3 / 自定义，已有内容随页面缩放。"),
        ("加对象", "“插入”选项卡点“文本框 / 矩形 / 椭圆 / 直线 / 箭头”后，在幻灯片上单击（默认大小）或拖动绘制，画完保持选中；“图片”从本机选择图片文件。"),
        ("调对象", "拖动移动、拖八个控点缩放，方向键微调；“形状格式”选项卡或右键菜单设置填充、轮廓、叠放次序与对齐；“视图 › 属性面板”可精确输入位置与尺寸。"),
        ("查找替换", "Ctrl+F打开查找面板，命中处高亮并可上下跳转；点“替换…”展开替换，支持逐个替换与全部替换。"),
        ("保存", "Ctrl+S首次保存弹出另存为，之后直接覆盖；保存后保存按钮变灰、标题栏的 * 号消失。原生格式为 .pptx。"),
        ("放映", "F5 从头放映，Shift+F5 从当前页放映；空格 / → / N 下一页，← / P 上一页，数字 + 回车跳页，Esc 退出并停在放映结束的那一页。"),
        ("演讲者视图", "接上外接屏后放映会自动进入演讲者视图；单屏可按 Alt+F5 预览：当前页、下一页、备注与计时。"),
    ]
    table(doc, ["步骤", "怎么做"], [[str(i + 1) + "　" + s[0], s[1]] for i, s in enumerate(steps)], widths=[3.4, 13.8])

    heading(doc, "4　功能范围：与 PowerPoint 的逐项对照")
    baseline = read_text(os.path.join(docs_dir, "PowerPoint常用功能清单与交互模式基线.md"))
    para(doc, "本期覆盖 22 项常用功能、18 条操作路径、29 条交互规则，对 13 处 PowerPoint 本身有两种做法的场景给出唯一做法，"
              "并说明 11 类本期不做的能力在打开与保存时如何处理。完整内容见随包的《PowerPoint 常用功能与交互规则》"
              "（Word 版与 Excel 对照表），下表是其中的功能全集。")
    para(doc, "那份清单是最初定范围时写的。此后的版本又补上了其中几类“本期不做”的能力：表格的插入与编辑、图表的显示、导出 PDF 与打印、"
              "隐藏幻灯片、页面背景、对象旋转、选中文字单独设格式（含字体、删除线、行距），以及打开 .ppsx / .potx。"
              "这些新增能力的用法与不足见第 6 节和第 10 节，以本说明为准。", 12, color=MUTED)
    rows = []
    for line in baseline.splitlines():
        if line.startswith("| B-F"):
            cells = [c.strip() for c in line.strip().strip("|").split("|")]
            if len(cells) >= 6:
                rows.append([cells[0], cells[2], cells[3], cells[5]])
    table(doc, ["编号", "功能", "PowerPoint 入口", "VP Proj 入口"], rows, widths=[2.0, 3.8, 6.0, 5.4], size=10)

    heading(doc, "5　常用快捷键")
    keys = [
        ["Ctrl+N", "新建演示文稿"], ["Ctrl+M", "新建幻灯片"], ["Ctrl+S", "保存"],
        ["Ctrl+Shift+S", "另存为"], ["Ctrl+Z", "撤销"], ["Ctrl+Y", "恢复"],
        ["Ctrl+C / X / V", "复制 / 剪切 / 粘贴幻灯片（缩略图区）；画布上 Ctrl+V 可粘贴别处复制的文字、截图或图片"], ["Delete", "删除整页（缩略图区）/ 删除对象（画布）"],
        ["Alt+↑ / Alt+↓", "上移 / 下移当前页"], ["Ctrl+F", "查找与替换（仅正文对象）"],
        ["F5 / Shift+F5", "从头放映 / 从当前页放映"], ["空格 / → / PageDown", "放映时下一页"],
        ["← / PageUp", "放映时上一页"], ["数字 + 回车", "放映时跳到指定页"], ["Esc", "退出放映 / 退出文本编辑"],
        ["N / P", "放映时下一页 / 上一页"], ["Home / End", "放映时跳到首页 / 末页"],
        ["Alt+F5", "单屏预览演讲者视图"], ["B / W", "放映时黑屏 / 白屏，再按一次恢复"],
        ["Ctrl+B / I / U", "加粗 / 倾斜 / 下划线（选中了文字时只改选中的字）"], ["Ctrl+P", "打印（先导出 PDF，再交给系统的打印程序）"], ["Ctrl+L / Ctrl+E / Ctrl+R", "段落左对齐 / 居中 / 右对齐"],
        ["Ctrl+] / Ctrl+[", "增大 / 减小字号（按 PowerPoint 的字号档位，如 32 → 36）"],
        ["Tab / Shift+Tab", "正文降一级 / 升一级；未编辑文字时在对象间切换选择"],
        ["方向键 / Shift+方向键", "微调所选对象位置（小步 / 大步）"], ["F2", "进入所选对象的文字编辑"],
        ["Ctrl+A", "编辑文字时全选文字；否则全选当前页对象"],
    ]
    para(doc, "文字格式也可以在“开始”选项卡的「字体」「段落」组点按：字体、字号、加粗、倾斜、下划线、删除线、字体颜色、行距。"
              "只选中对象时作用于该对象的全部文字；正在编辑文字且选中了一部分文字时只改选中的字；没有选区时改光标所在的整段。"
              "行距、对齐、项目符号始终按段落生效。放映时只有 Esc 能退出。", 12, color=MUTED)
    table(doc, ["快捷键", "作用"], keys, widths=[5.2, 12.0])

    heading(doc, "6　文件互操作")
    bullet(doc, "原生格式 .pptx（Office Open XML，ECMA-376）；保存采用原子写：先写临时包再替换，写入失败不破坏原文件。")
    bullet(doc, "保存的文件按 ECMA-376 逐项核对通过。2026-12-15 的版本已在 Windows 11 实机与 PowerPoint 2021 对照："
              "PowerPoint 生成的文件在本软件中打开后占位符位置与字号正确；本软件保存的文件在 PowerPoint 中可正常打开，无修复提示。"
              "2026-12-16 界面与编辑能力重做后新增写出的内容（倾斜、下划线、字体颜色、直线与箭头、段落缩进）已由自检做保存—重开核对，"
              "但尚未再次用 PowerPoint 打开确认（见第 10 节）。")
    bullet(doc, "打开的既有文件以原文件为基底保存：不做修改直接保存时，除文档属性里的修改时间外，文件里每个部件都与原文件逐字节相同；"
              "改了某一页，只有那一页变化，而且只改动被编辑的属性。")
    bullet(doc, "可以打开 .pptx、.ppsx（放映文件）与 .potx（模板，按未命名的新文稿打开）；旧版二进制格式 .ppt / .pps / .pot 不支持，"
              "请先在 PowerPoint 中另存为 .pptx。")
    bullet(doc, "表格：插入 → 表格，在网格里选行列数；双击单元格改字，Tab / Shift+Tab 换格，在最后一格按 Tab 自动加一行；"
              "右键单元格可在上下左右插入行列或删除行列。打开的文件里的表格同样可以改，保存时只改动被改过的单元格。"
              "不支持合并 / 拆分单元格（含合并格的表格只能改字）、单元格底色与边框设置、更换表格样式。")
    bullet(doc, "图表：柱形、条形、折线、面积、饼图、圆环、散点图按文件里保存的数据画出（标题、坐标轴、图例）。图表只能看，不能改数据或新建；"
              "其它类型的图表、SmartArt、嵌入对象显示为带说明文字的虚线框。")
    bullet(doc, "导出与打印：文件 → 导出为 PDF，一页一张幻灯片（整页图像，文字不可选中）；文件 → 打印（Ctrl+P）先生成 PDF 再交给系统的打印 / 查看程序。")
    bullet(doc, "隐藏幻灯片：缩略图右键 → 隐藏幻灯片；隐藏的页在缩略图里变淡，放映时跳过。")
    bullet(doc, "背景与旋转：设计 → 背景可设纯色或图片背景；选中对象后拖上方的圆形手柄旋转（靠近 15° 的倍数会吸附），"
              "或用 排列 → 向左 / 向右旋转 90°。旋转后的文字和图片跟着转；自由形状按原路径显示。")
    bullet(doc, "因此本软件不能编辑的内容——动画、图表、SmartArt、组合、批注、音视频、OLE、超链接、形状效果、"
              "扩展切换效果、分节、自定义母版与版式——保存后仍原样留在文件里。")
    bullet(doc, "形状用到的主题色解析成具体颜色显示；页、版式、母版的背景色或背景图，以及母版与版式上的徽标、色块等装饰图形"
              "画在页面内容之下；组合里的形状和图片逐个画出（只读）。")
    bullet(doc, "文字：给选中的几个字单独设加粗、倾斜、下划线、删除线、字号、颜色、字体，保存时只在格式变化处拆开原有的文字段，"
              "没碰到的文字（含超链接）一个字节都不动；一段里混用的字号、字体按各自的画。"
              "字体表列出这台电脑上装着的常用字体；选了这台电脑没有的字体时，字体名照样存进文件，但这里用默认字体显示。"
              "只能显示 TrueType 字体；粗体、斜体由常规字形合成。两端对齐、字符间距、上下标未做。")
    bullet(doc, "加密文件（设了密码）与启用宏的 .pptm 会明确拒绝并提示原因；请先在 PowerPoint 中另存为普通 .pptx。")

    heading(doc, "7　界面与视觉规范")
    para(doc, "界面按《设计参考文档》实现：明亮、干净、轻量的企业级风格；品牌主色 #9F67D2，操作紫 #8752B7，悬浮加深到 #6F3F95；"
              "间距 4px 基准；输入框与按钮圆角 6—8px，卡片 8—12px，弹窗 12—14px；图标为线性图标，常规 16—20px、线宽 1.5—2px；"
              "中文首选阿里巴巴普惠体，缺失时依次回退微软雅黑、苹方、黑体、Noto Sans SC。"
              "同一组件在默认、悬浮、选中、禁用、加载、错误状态下的尺寸与位置不变，只改配色。")

    heading(doc, "8　双平台差异")
    para(doc, "Windows 与 Linux 是同一套源码、同一套绘制指令：界面布局、快捷键（都用 Ctrl）、编辑结果、放映画面、保存出的文件逐条一致，"
              "同一份文稿在两端互相打开无差别。差异只在与系统打交道的几处：")
    table(doc, ["项目", "Windows", "Linux"], [
        ["标题栏", "系统标题栏", "桌面窗口管理器的标题栏；没有窗口管理器时程序自绘标题栏"],
        ["打开 / 保存对话框", "系统文件对话框", "zenity / kdialog 的系统对话框；都没有时用内置对话框"],
        ["全屏放映", "窗口去边框铺满屏幕", "向窗口管理器申请全屏；没有窗口管理器时铺满屏幕"],
        ["中文输入法", "系统输入法（IMM）", "桌面输入法（经 XIM 接入，如 fcitx、ibus）"],
        ["JPEG / GIF / BMP 图片显示", "系统解码器", "桌面自带的 gdk-pixbuf；缺少时显示占位框，文件内容不受影响"],
        ["放映开始 / 结束提示音", "系统提示音", "无"],
        ["运行时", "安装包自带", "安装包自带"],
    ], widths=[4.2, 5.2, 7.8])

    heading(doc, "9　随包内容与存放位置")
    table(doc, ["文件", "用途"], [
        ["VP Proj 交付使用说明.docx", "本说明：安装、上手、功能对照、快捷键、已知边界。"],
        ["PowerPoint 常用功能与交互规则.docx", "22 项功能、18 条路径、29 条规则、13 处唯一做法、11 类排除项处置的完整清单。"],
        ["PowerPoint 常用功能与交互规则.xlsx", "同一份清单的表格版：功能、路径、规则、裁决、排除项五张工作表，便于筛选与验收打勾。"],
        ["设计参考文档要点.md", "界面配色、字号、间距、组件、图标、动效的逐条实现依据。"],
        ["演示文稿模板.pptx", "空白演示文稿模板（16:9，一页标题版式），双击即可在 PowerPoint 或本软件中打开。"],
        ["源码包（.zip）", "全部源码、四个自检程序、双平台构建脚本与一键验证脚本。"],
        ["VP Proj 构建运行验证记录.docx", "逐项验证结论、Windows 实机走查记录、各轮修正的缺陷清单与尚未执行的项（最新一轮见第十节）。"],
    ], widths=[6.4, 10.8])

    heading(doc, "10　已知边界与补齐办法")
    items = [
        ("新版本保存的文件尚未再次用 PowerPoint 打开确认",
         "2026-12-16 的版本重做了界面与编辑能力，保存时新增写出倾斜、下划线、字体颜色、直线与箭头、段落缩进等内容。"
         "这些内容已由自检做保存—重开核对，文件各部件均为合法 XML；但验证用的 Windows 机器没有安装 PowerPoint，"
         "“在 PowerPoint 中打开无修复提示”这一条对新版本尚未执行。"
         "补齐办法：用本软件新建一份含上述内容的文稿并保存，在 PowerPoint 中打开，确认无修复提示且内容一致。"),
        ("接外接屏后的双屏放映画面待复核",
         "单屏放映、翻页、切换效果、Alt+F5 演讲者视图已在 Windows 11 实机走查通过；"
         "「接外接屏后观众屏不显示备注与计时」需要在有第二块屏的机器上看一次。"
         "补齐办法：接一块外接屏并设为「扩展」，按 F5 从头放映，核对观众屏只有画面、本机屏显示备注与计时。"),
        ("Linux 上已验证与未验证的范围",
         "linux-x64 安装包已在 Ubuntu 22.04（X11）上实际启动并操作：建窗、中英文键入、快捷键、鼠标拖画与右键菜单、滚轮、"
         "系统对话框与内置对话框的打开 / 保存 / 覆盖确认、插入 JPEG、剪贴板与其它程序互通、窗口最大化、全屏放映与退出、未保存关窗确认、150% 缩放。"
         "尚未验证：真实中文输入法（fcitx / ibus）的组字与候选窗位置、Wayland 会话（经 XWayland）、KDE 的 kdialog、多屏放映，"
         "以及 linux-arm64 安装包（已构建并通过文件级核对，没有 ARM64 设备可运行）。"
         "补齐办法：在对应环境解压安装包运行 ./vp-proj，按本文第 3 节走一遍。"),
        ("不再提供 macOS 安装包",
         "本版本的交付平台是 Windows 与 Linux。源码里保留了早期的 macOS 窗口层代码，但它从未在 macOS 上运行过，不构建、不交付、不承诺可用。"),
        ("高缩放比例未逐屏核对",
         "Windows 实机走查在 100% 缩放下进行，125% 缩放由自检按像素核对；Linux 上实际看过 150% 缩放。其余缩放比例下字号与换行仍需确认。"
         "补齐办法：在“显示设置”里分别切到 125%、150%、200%，核对文字不截断、按钮不重叠。"),
        ("本版本不做的能力",
         "对象级逐项动画、SmartArt、音视频的编辑，图表数据的编辑，合并单元格，以及旧版 .ppt 文件的打开不在本版本范围内；"
         "打开带这些内容的 .pptx 后再保存，这些内容原样保留在文件里。"),
        ("新增功能的已知不足",
         "表格不能合并 / 拆分单元格、不能设单元格底色与表格样式，显示配色按默认样式近似；图表只读，雷达、气泡、组合图等类型仍是虚线框；"
         "导出的 PDF 是整页图像，文字不可选中，打印没有自带的设置对话框；没有选区时改文字格式作用于光标所在的整段；"
         "OpenType-CFF 字体和本机没装的字体用默认字体显示；正在编辑旋转对象的文字时文字按不旋转显示；带孔的自由形状不挖孔；"
         "三角形、箭头、圆角矩形等常见形状按默认尺寸参数的轮廓显示，其余少见形状仍画成矩形；阴影、渐变过渡等效果不显示；"
         "渐变背景只取第一个颜色，背景图一律铺满整页；页脚、日期、页码不显示；动画不播放。"
         "补齐办法：需要这些能力时用 PowerPoint 打开同一文件；本软件保存不会破坏这些内容。"),
        ("保存结果尚未用 PowerPoint 打开确认",
         "新的保存方式已由自检逐部件比对，并用 LibreOffice 打开核对过页数与文字；验证机上没有安装 PowerPoint，"
         "未做“PowerPoint 打开 → 另存 → 再打开”的往返。补齐办法：在装有 PowerPoint 的机器上打开本软件保存的文件，确认无修复提示。"),
    ]
    for title, body in items:
        para(doc, "● " + title, 13, bold=True, space_after=2)
        para(doc, body, 12, color=MUTED, indent=0.6)

    heading(doc, "附录 A　设计参考文档要点")
    para(doc, "以下为界面实现所依据的设计要点原文摘录，便于核对界面行为：")
    for block in read_text(os.path.join(docs_dir, "设计参考文档要点.md")).split("\n\n"):
        text = block.strip()
        if text and not text.startswith("#"):
            bullet(doc, text, size=11)

    doc.save(out_path)
    return out_path


_INLINE = re.compile(r"(\*\*[^*]+\*\*|`[^`]+`)")


def _rich(paragraph, text, size=12):
    """把行内的 **粗体** 与 `代码` 渲染成不同字体的片段。"""
    for part in _INLINE.split(text):
        if not part:
            continue
        if part.startswith("**") and part.endswith("**"):
            _font(paragraph.add_run(part[2:-2]), size=size, bold=True)
        elif part.startswith("`") and part.endswith("`"):
            run = paragraph.add_run(part[1:-1])
            run.font.name = "Consolas"
            run.font.size = Pt(size - 1)
        else:
            _font(paragraph.add_run(part), size=size)


def _cells(line):
    return [c.strip() for c in line.strip().strip("|").split("|")]


def build_verification(out_path, gate_path):
    """把可执行验证记录（Markdown）转成 Word 文档：标题、表格、列表与粗体。"""
    doc = Document()
    lines = read_text(gate_path).splitlines()
    i = 0
    while i < len(lines):
        line = lines[i]
        if line.startswith("# "):
            para(doc, line[2:], 20, True, BRAND, space_after=10)
        elif line.startswith("## "):
            heading(doc, line[3:], 1)
        elif line.startswith("### "):
            heading(doc, line[4:], 2)
        elif line.startswith("|"):
            block = []
            while i < len(lines) and lines[i].startswith("|"):
                block.append(lines[i]); i += 1
            i -= 1
            header = _cells(block[0])
            # 单元格内容里若出现竖线，拆出来的列数会与表头不一致：按表头列数补齐或截断。
            rows = [(c + [""] * len(header))[:len(header)] for c in (_cells(r) for r in block[2:])]
            t = table(doc, header, rows, size=10)
            # 单元格内保留粗体 / 代码标记
            for r, row in enumerate(rows, start=1):
                for c, value in enumerate(row):
                    cell = t.rows[r].cells[c]
                    cell.text = ""
                    _rich(cell.paragraphs[0], value, size=10)
        elif line.startswith("- "):
            p = doc.add_paragraph(style="List Bullet")
            p.paragraph_format.space_after = Pt(3)
            _rich(p, line[2:])
        elif line.strip():
            p = doc.add_paragraph()
            p.paragraph_format.space_after = Pt(6)
            p.paragraph_format.line_spacing = 1.5
            _rich(p, line)
        i += 1
    doc.save(out_path)
    return out_path


if __name__ == "__main__":
    cmd = sys.argv[1]
    if cmd == "manual":
        print(build_manual(sys.argv[2], sys.argv[3]))
    else:
        print(build_verification(sys.argv[2], sys.argv[3]))