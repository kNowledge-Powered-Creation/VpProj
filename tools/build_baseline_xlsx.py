# -*- coding: utf-8 -*-
"""生成 PowerPoint 常用功能与交互规则一览表（xlsx）：功能、路径、规则、裁决、排除项五张表。"""
import re
import sys

from openpyxl import Workbook
from openpyxl.styles import Alignment, Font, PatternFill, Border, Side

BRAND = "9F67D2"
FONT = "Microsoft YaHei"


def rows_of(text, prefix, expected=8):
    rows = []
    for line in text.splitlines():
        if line.startswith("| " + prefix):
            cells = [c.strip() for c in line.strip().strip("|").split("|")]
            if set("".join(cells)) <= set("-: "):
                continue
            if len(cells) > expected:
                # 单元格内含 | 时按列数合并多余片段
                cells = cells[:expected - 1] + [" | ".join(cells[expected - 1:])]
            rows.append(cells)
    return rows


def sheet(wb, title, header, rows, widths):
    ws = wb.create_sheet(title)
    ws.append(header)
    for row in rows:
        ws.append(row)
    head_fill = PatternFill("solid", fgColor="F6F0FA")
    thin = Side(style="thin", color="E6E6EB")
    for cell in ws[1]:
        cell.font = Font(name=FONT, bold=True, size=11)
        cell.fill = head_fill
        cell.alignment = Alignment(vertical="center", wrap_text=True)
    for row in ws.iter_rows(min_row=2):
        for cell in row:
            cell.font = Font(name=FONT, size=10)
            cell.alignment = Alignment(vertical="top", wrap_text=True)
            cell.border = Border(left=thin, right=thin, top=thin, bottom=thin)
    for i, w in enumerate(widths, 1):
        ws.column_dimensions[ws.cell(row=1, column=i).column_letter].width = w
    ws.freeze_panes = "A2"
    return ws


def main(src, dst):
    text = open(src, encoding="utf-8").read()
    wb = Workbook()
    wb.remove(wb.active)

    features = rows_of(text, "B-F", 7)
    sheet(wb, "功能清单", ["编号", "视角", "功能", "PowerPoint 入口", "VP Proj 入口", "路径", "文件产物落点"],
          features, [10, 14, 22, 30, 34, 10, 34])

    paths = rows_of(text, "B-P")
    sheet(wb, "操作路径", ["编号", "意图", "步骤", "执行后的界面落点"], paths, [10, 18, 44, 48])

    rules = rows_of(text, "B-R")
    sheet(wb, "交互规则", ["编号", "绑定路径", "规则内容"], rules, [10, 12, 82])

    decisions = rows_of(text, "B-D")
    sheet(wb, "互斥裁决", ["编号", "主题", "歧义", "采纳（唯一实现）", "废止（不得实现）", "依据"],
          decisions, [10, 14, 34, 30, 26, 30])

    exclusions = rows_of(text, "B-X")
    sheet(wb, "排除项处置", ["编号", "被排除的能力", "PowerPoint 入口", "本期处理方式", "打开既有文件时", "保存时"],
          exclusions, [10, 18, 18, 46, 24, 14])

    wb.save(dst)
    return {"功能": len(features), "路径": len(paths), "规则": len(rules), "裁决": len(decisions), "排除项": len(exclusions)}


if __name__ == "__main__":
    print(main(sys.argv[1], sys.argv[2]))