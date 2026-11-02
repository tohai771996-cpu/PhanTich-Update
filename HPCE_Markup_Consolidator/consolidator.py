# -*- coding: utf-8 -*-
"""
Module: consolidator.py
Mục đích: Gom nhóm các markup giống nhau giữa các Panel/Cột,
          phát hiện sự trùng khớp ý kiến giữa các bên tư vấn,
          và sắp xếp dữ liệu 2 cấp chuẩn hóa.
"""

import re
from collections import defaultdict


# Từ điển từ khóa kỹ thuật để đối chiếu chéo giữa các bên tư vấn
TECH_TOPICS = [
    {
        "id": "grout_tube_100mm",
        "topic": "Ống gen grout (Grout tubes) bước 100mm theo tiêu chuẩn nhà máy Hunter Precast",
        "keywords": ["grout tube", "increments of 100mm", "100mm increment", "all gt", "gt to be in 100mm", "gt 100mm"],
        "category": "Cột (Columns) & Dowel Plan",
        "action_note": "Cập nhật chiều dài toàn bộ ống gen về đúng bội số 100mm (HP Std)"
    },
    {
        "id": "temp_brackets_ferrules",
        "topic": "Bổ sung chờ ferrule và bản mã/bát giằng tạm (Temporary brackets / Fish plates)",
        "keywords": ["temporary bracket", "fish plate", "fishplate", "provide ferrule to allow", "brackets: all panels"],
        "category": "Tấm Tường (Panels) & Layout",
        "action_note": "Bố trí ferrule chờ trên các tấm tường liền kề để lắp bát giằng tạm theo yêu cầu"
    },
    {
        "id": "double_row_ferrules_slab",
        "topic": "Bố trí 2 hàng Ferrule (Double row @200) cho liên kết sàn dày / tải lớn",
        "keywords": ["double row of ferrule", "2-rows of ferrule", "large planter load", "large tank load", "slab, d>250mm", "d>250"],
        "category": "Tấm Tường (Panels)",
        "action_note": "Thiết kế 2 hàng ferrule bước 200mm theo Typical Detail BG&E cho sàn tải trọng lớn"
    },
    {
        "id": "transition_dowels",
        "topic": "Chỉ định dowels thép chuyển tiếp cột (Transition dowels: 6N40, 4N40, 4N32, 6N36)",
        "keywords": ["6n40", "4n40", "4n32", "6n36", "dowels for transition", "transition dowel"],
        "category": "Cột (Columns)",
        "action_note": "Ghi chú và thể hiện đúng đường kính, số lượng thép dowel chuyển tiếp theo chỉ định BG&E"
    },
    {
        "id": "dowel_schedule_table",
        "topic": "Bổ sung bảng thống kê Dowel Schedule theo tiêu chuẩn nhà máy trên Dowel Plan",
        "keywords": ["dowel schedule", "table showing dowel", "dowel mp", "table of dowels"],
        "category": "Mặt Bằng & Mặt Cắt (Layout)",
        "action_note": "Bổ sung bảng tổng hợp Dowel Schedule trên bản vẽ Ground Floor Dowel Plan"
    },
    {
        "id": "peno_reinforcement_ferrules",
        "topic": "Thép gia cường quanh lỗ mở (Peno) và phối hợp sử dụng ferrule thay thế bẻ thép",
        "keywords": ["around peno", "around opening", "n12-200", "couplers as shown", "m20 ferrule", "m20 ferrules instead of cranking"],
        "category": "Tấm Tường (Panels)",
        "action_note": "Cập nhật thép gia cường 1N16 EF & lưới N12-200 quanh lỗ mở; xác nhận dùng ferrule M20"
    },
    {
        "id": "slab_fall_ramp",
        "topic": "Kiểm tra độ dốc sàn ram dốc (Ensure that slab fall is allowed for & Ramp RLs)",
        "keywords": ["slab fall is allowed", "slab fall", "ramp rls", "ramp rl"],
        "category": "Cột (Columns) & Marking Plan",
        "action_note": "Rà soát cao độ đáy cột và độ dốc mặt sàn theo bản vẽ Kiến trúc / Kết cấu cập nhật"
    },
    {
        "id": "lifters_columns",
        "topic": "Quy cách bố trí Lifter cẩu cột: 2 lifter hông và 1 lifter đỉnh (Side & Top Lifters)",
        "keywords": ["two side lifter", "single lifter on the other", "lifter on top", "lifters"],
        "category": "Cột (Columns)",
        "action_note": "Bố trí 2 lifter cạnh bên và 1 lifter đỉnh cho các cột đặc biệt theo Hunter Precast"
    },
    {
        "id": "exposed_edge",
        "topic": "Ghi chú 'EXPOSED EDGE' trên mép cột và panel nhìn thấy ngoài công trình",
        "keywords": ["exposed edge", "visible edge", "exposed edge all sides"],
        "category": "Dự Án Chung (General)",
        "action_note": "Thêm ghi chú 'EXPOSED EDGE' trên các cạnh vát nhìn thấy để nhà máy hoàn thiện nhẵn"
    },
    {
        "id": "propping_plan",
        "topic": "Bổ sung bản vẽ chống tạm (Propping Plan) sử dụng cây chống Unicorr/Acrow props",
        "keywords": ["propping plan", "missing a propping plan", "propping"],
        "category": "Dự Án Chung (General)",
        "action_note": "Lập bản vẽ Propping Plan thể hiện vị trí chân chống tạm theo chuẩn Unicorr"
    }
]


def normalize_content(text):
    """Chuẩn hóa chuỗi văn bản để so sánh nội dung trùng lặp."""
    if not text:
        return ""
    # Chuyển chữ thường, xóa dấu ngắt dòng và khoảng trắng thừa
    s = re.sub(r'[\r\n\t]+', ' ', text).strip().lower()
    s = re.sub(r'\s+', ' ', s)
    return s


def consolidate_markups(raw_records):
    """
    Xử lý gom nhóm các markup:
    1. Đánh dấu các chủ đề trùng khớp giữa các bên tư vấn (Cross-Consultant Collision).
    2. Sắp xếp lại danh sách Raw Records theo 2 cấp: Consultant ➔ Số trang PDF.
    3. Gom nhóm dữ liệu cho các sheet: Tấm Tường, Cột, Layout.
    4. Xây dựng bảng Master cho Sheet 1 Tổng Hợp Toàn Bộ.
    """
    # 1. Phát hiện chủ đề trùng khớp chéo (Cross-Consultant Matching)
    # Xác định các topic xuất hiện ở từng record
    for rec in raw_records:
        norm_txt = normalize_content(rec["content"])
        rec["matched_topic"] = None
        rec["is_matched"] = False

        for topic in TECH_TOPICS:
            for kw in topic["keywords"]:
                if kw in norm_txt:
                    rec["matched_topic"] = topic
                    break
            if rec["matched_topic"]:
                break

    # Đếm số lượng Consultant cho mỗi topic
    topic_consultants = defaultdict(set)
    for rec in raw_records:
        if rec["matched_topic"]:
            topic_consultants[rec["matched_topic"]["id"]].add(rec["consultant"])

    # Chỉ đánh dấu "CÓ (Trùng khớp)" khi topic có từ 2 bên tư vấn cùng tham gia
    matched_topic_ids = {t_id for t_id, c_set in topic_consultants.items() if len(c_set) >= 2}

    for rec in raw_records:
        if rec["matched_topic"] and rec["matched_topic"]["id"] in matched_topic_ids:
            rec["is_matched"] = True
            rec["match_status"] = "CÓ (Trùng khớp)"
        else:
            rec["is_matched"] = False
            rec["match_status"] = "Độc lập"

    # 2. Sắp xếp danh sách Raw Records theo 2 cấp:
    # Level 1: Consultant (BG&E -> GWH -> Hunter Precast -> Khác)
    # Level 2: Số trang PDF tăng dần (1, 2, 3.. 31)
    cons_order_map = {"BG&E": 1, "GWH": 2, "Hunter Precast": 3}

    def get_sort_key(r):
        c_prio = cons_order_map.get(r["consultant"], 99)
        pg_num = r.get("page_num", 9999)
        fn = r.get("file_name", "")
        elem = r.get("element", "")
        return (c_prio, pg_num, fn, elem)

    sorted_raw_records = sorted(raw_records, key=get_sort_key)
    # Đánh lại STT
    for idx, r in enumerate(sorted_raw_records, 1):
        r["stt"] = idx

    # 3. Gom nhóm theo Hạng mục (Tấm tường, Cột, Layout)
    def group_by_category(records, filter_func):
        cat_records = [r for r in records if filter_func(r)]
        grouped = defaultdict(list)
        for r in cat_records:
            # Gom theo nội dung chuẩn hóa và bên tư vấn
            norm = normalize_content(r["content"])
            grouped[norm].append(r)

        result_rows = []
        for norm, items in grouped.items():
            first = items[0]
            elements = sorted(list(set(it["element"] for it in items)))
            elem_summary = ", ".join(elements) if len(elements) <= 4 else f"{elements[0]} ~ {elements[-1]} ({len(elements)} cấu kiện)"
            consultants = sorted(list(set(it["consultant"] for it in items)))
            authors = sorted(list(set(it["author"] for it in items)))

            has_match = any(it["is_matched"] for it in items)

            result_rows.append({
                "content": first["content"],
                "elements": elem_summary,
                "elem_count": len(elements),
                "consultant": " & ".join(consultants),
                "author": ", ".join(authors),
                "is_matched": has_match,
                "match_label": "CÓ (Trùng khớp)" if has_match else "Độc lập",
                "sample_file": first["file_name"]
            })
        # Sắp xếp các dòng trùng khớp lên trên, sau đó theo số lượng cấu kiện giảm dần
        result_rows.sort(key=lambda x: (not x["is_matched"], -x["elem_count"]))
        return result_rows

    # Filter Tấm tường (GFP)
    wall_rows = group_by_category(
        raw_records,
        lambda r: "GFP" in r["element"].upper() or "PANEL" in r["file_name"].upper()
    )

    # Filter Cột (GFC)
    col_rows = group_by_category(
        raw_records,
        lambda r: "GFC" in r["element"].upper() or "COLUMN" in r["file_name"].upper()
    )

    # Filter Layout
    layout_rows = group_by_category(
        raw_records,
        lambda r: ("LAYOUT" in r["file_name"].upper() or "MARKING" in r["file_name"].upper() or
                   "DOWEL" in r["element"].upper() or "PROPPING" in r["element"].upper() or
                   "DỰ ÁN CHUNG" in r["element"].upper() or "GENERAL" in r["element"].upper())
    )

    # 4. Xây dựng Bảng Master cho Sheet 1 Tổng Hợp Toàn Bộ
    master_rows = []

    # 4.1. Thêm các topic trùng khớp giữa các bên (Tô màu vàng)
    for topic in TECH_TOPICS:
        if topic["id"] in matched_topic_ids:
            recs = [r for r in raw_records if r["matched_topic"] and r["matched_topic"]["id"] == topic["id"]]
            cons_set = sorted(list(set(r["consultant"] for r in recs)))
            elems = sorted(list(set(r["element"] for r in recs if r["element"])))
            elem_text = ", ".join(elems) if len(elems) <= 4 else f"{elems[0]} ~ {elems[-1]} ({len(elems)} cấu kiện)"

            # Chi tiết ý kiến từng bên
            detail_lines = []
            for c in cons_set:
                c_recs = [r for r in recs if r["consultant"] == c]
                sample_txt = c_recs[0]["content"].replace('\n', ' ')
                if len(sample_txt) > 90:
                    sample_txt = sample_txt[:90] + "..."
                author_sample = c_recs[0]["author"]
                detail_lines.append(f"• {c} ({author_sample}): '{sample_txt}'")

            master_rows.append({
                "category": topic["category"],
                "target_elements": elem_text,
                "elem_count": len(elems) if elems else len(recs),
                "consultants": " & ".join(cons_set),
                "summary_topic": topic["topic"],
                "detail_consultants": "\n".join(detail_lines),
                "is_matched": True,
                "match_label": "CÓ (TRÙNG KHỚP)",
                "action_note": topic["action_note"]
            })

    # 4.2. Thêm các ý kiến độc lập nổi bật (Hunter Precast, GWH, BG&E)
    independent_recs = [r for r in raw_records if not r["is_matched"]]
    grouped_indep = defaultdict(list)
    for r in independent_recs:
        norm = normalize_content(r["content"])
        grouped_indep[norm].append(r)

    # Sắp xếp nhóm độc lập: Hunter Precast trước, sau đó GWH, BG&E
    sorted_indep_groups = sorted(
        grouped_indep.values(),
        key=lambda grp: (
            0 if "HUNTER" in grp[0]["consultant"].upper() else (1 if "GWH" in grp[0]["consultant"].upper() else 2),
            -len(grp)
        )
    )

    for grp in sorted_indep_groups:
        first = grp[0]
        elems = sorted(list(set(r["element"] for r in grp if r["element"])))
        elem_text = ", ".join(elems) if len(elems) <= 3 else f"{elems[0]} ~ {elems[-1]} ({len(elems)} cấu kiện)"

        category = "Dự Án Chung"
        if "GFC" in elem_text or "COLUMN" in first["file_name"].upper():
            category = "Cột (Columns)"
        elif "GFP" in elem_text or "PANEL" in first["file_name"].upper():
            category = "Tấm Tường (Panels)"
        elif "LAYOUT" in first["file_name"].upper() or "MARKING" in first["file_name"].upper():
            category = "Mặt Bằng & Mặt Cắt (Layout)"

        short_content = first["content"].replace("\n", " ").strip()
        if len(short_content) > 100:
            short_content = short_content[:100] + "..."

        master_rows.append({
            "category": category,
            "target_elements": elem_text,
            "elem_count": len(elems) if elems else len(grp),
            "consultants": first["consultant"],
            "summary_topic": short_content,
            "detail_consultants": f"• {first['consultant']} ({first['author']}): '{first['content'].replace(chr(10), ' ')}'",
            "is_matched": False,
            "match_label": "Độc lập",
            "action_note": "Xem xét và xử lý theo yêu cầu của tư vấn"
        })

    return {
        "master_rows": master_rows,
        "wall_rows": wall_rows,
        "col_rows": col_rows,
        "layout_rows": layout_rows,
        "sorted_raw_records": sorted_raw_records,
        "total_raw_count": len(raw_records),
        "total_panels": len([r for r in raw_records if "GFP" in r["element"]]),
        "total_columns": len([r for r in raw_records if "GFC" in r["element"]]),
        "consultant_counts": dict(defaultdict(int, {r["consultant"]: sum(1 for x in raw_records if x["consultant"] == r["consultant"]) for r in raw_records}))
    }
