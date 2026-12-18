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
        "id": "single_lifter_top",
        "topic": "Bố trí 1 lifter đỉnh cột theo tiêu chuẩn Hunter Precast (Single top lifter: GFC001 ~ GFC031)",
        "keywords": ["single lifter on top", "hp prefers single lifter on top", "requires a single lifter on top", "single lifter to top", "lifter to top"],
        "category": "Cột (Columns)",
        "force_matched": True,  # GWH chỉ định theo tiêu chuẩn Hunter Precast
        "action_note": "Bố trí 1 lifter đỉnh cột theo chỉ định Hunter Precast / GWH"
    },
    {
        "id": "transition_grout_tubes",
        "topic": "Chiều dài ống gen 1200mm (N40) và 1000mm (N32) cho cột chuyển tiếp (GFC016, 21, 22, 23, 25)",
        "keywords": ["1200mm grout tubes", "1000mm grout tubes", "grout tubes for n40", "grout tubes for n32"],
        "category": "Cột (Columns)",
        "force_matched": True,  # Chiều dài ống gen theo bước 100mm tiêu chuẩn Hunter Precast
        "action_note": "Cập nhật chiều dài ống gen 1200mm cho dowel N40 và 1000mm cho dowel N32 (bội số 100mm)"
    },
    {
        "id": "column_ties_interference",
        "topic": "Xung đột vị trí ống gen với đai thép cột chuyển tiếp (GFC016)",
        "keywords": ["comp. tie", "column ties", "suit both column ties", "move down slightly"],
        "category": "Cột (Columns)",
        "force_matched": True,  # Phối hợp giữa ống gen GWH/HP và đai thép BG&E
        "action_note": "Dịch chuyển nhẹ vị trí ống gen GT xuống dưới để tránh vướng đai thép cột chuyển tiếp theo BG&E"
    },
    {
        "id": "temp_brackets_ferrules",
        "topic": "Bổ sung chờ ferrule và bản mã/bát giằng tạm (Temporary brackets / Fish plates)",
        "keywords": ["temporary bracket", "fish plate", "fishplate", "provide ferrule to allow", "brackets: all panels", "similar to this"],
        "category": "Tấm Tường (Panels) & Layout",
        "force_matched": True,  # GWH yêu cầu cấp bản vẽ gia công cho Hunter Precast
        "action_note": "Bố trí ferrule chờ trên các tấm tường liền kề để lắp bát giằng tạm theo yêu cầu"
    },
    {
        "id": "grout_tube_dowel_mismatch",
        "topic": "Sai lệch số lượng ống gen và dowel kết cấu (GFP017: 5 ống vs 6 dowels, GFP026: 4 ống vs 6)",
        "keywords": ["6/t70", "t70 nf", "grout tubes drawn", "shows 6 dowels", "st-4200", "st-4201", "add 6th grout tube", "5 tubes - update"],
        "category": "Tấm Tường (Panels)",
        "force_matched": True,  # Hunter Precast đối chiếu khớp bản vẽ kết cấu BG&E ST-4200/ST-4201
        "action_note": "Bổ sung ống gen thứ 6 trên GFP017 và hiệu chỉnh số lượng ống gen trên GFP026 khớp BG&E ST-4200/4201"
    },
    {
        "id": "bop_footing_rl",
        "topic": "Cao độ chân tấm B.O.P +5.320 so với móng BG&E GB4 và cao độ sàn Kiến trúc (GFP025 ~ GFP029)",
        "keywords": ["b.o.p +5.320", "gb4 footing", "sit on top of the bg&e", "st-0953", "st-0954", "a-5502", "top of bg&e gb4"],
        "category": "Tấm Tường (Panels) & Layout",
        "force_matched": True,  # Đối chiếu giữa kết cấu BG&E (GB4) và Kiến trúc (SSL 5.580)
        "action_note": "Xác nhận với Kiến trúc và BG&E về cao độ chân tấm B.O.P đặt trên móng GB4 (+5.320) hay trên sàn (+5.580/5.600)"
    },
    {
        "id": "gfp023_query",
        "topic": "Kiểm tra và xác nhận bản vẽ chế tạo tấm tường GFP023 (Thép & Lỗ khoét)",
        "keywords": ["gfp023"],
        "category": "Tấm Tường (Panels)",
        "force_matched": True,  # Cả BG&E và GWH đều đánh dấu nghi vấn trên GFP023
        "action_note": "Rà soát chi tiết thép và lỗ mở trên GFP023 theo ghi chú của BG&E và GWH"
    },
    {
        "id": "crane_capacity",
        "topic": "Khối lượng tấm tường Grid 1 vượt sức nâng cẩu tháp (Tower Crane Capacity Exceeded: GFP005 ~ GFP013)",
        "keywords": ["exceeds tower crane", "crane capacity", "tower crane", "beyond jib", "lifting gear", "tc2 j280", "tc1 j438", "panel weight"],
        "category": "Tấm Tường (Panels) & Marking Plan",
        "force_matched": False,
        "action_note": "Thống nhất phương án cẩu lắp giữa Hunter Precast và Tổng thầu GWH (tải trọng vượt sức nâng cẩu tháp TC1/TC2)"
    },
    {
        "id": "panel_dimensions_levels",
        "topic": "Rà soát kích thước hình học và cao độ chân tấm / đỉnh tấm (GFP001, GFP002, GFP003)",
        "keywords": ["310?", "95?", "1170?", "1150?", "160?", "55?", "+9850", "+9500", "+9810", "310", "350", "slab"],
        "category": "Tấm Tường (Panels)",
        "force_matched": False,
        "action_note": "Kiểm tra và cập nhật các kích thước đặt câu hỏi trên bản vẽ shop drawing tấm tường"
    },
    {
        "id": "mep_penetrations",
        "topic": "Phối hợp vị trí lỗ mở cơ điện, cấp thoát nước và PCCC (GFP028)",
        "keywords": ["mechanical", "hydraulics", "fire services penetrations"],
        "category": "Tấm Tường (Panels)",
        "force_matched": False,
        "action_note": "Phối hợp với nhà thầu cơ điện MEP để xác định chính xác vị trí lỗ khoét xuyên tấm"
    },
    {
        "id": "same_approach_gfp001",
        "topic": "Áp dụng giải pháp chi tiết tương tự bản vẽ GFP001",
        "keywords": ["same approach to dwg gfp001"],
        "category": "Tấm Tường (Panels)",
        "force_matched": False,
        "action_note": "Đồng bộ chi tiết và cách thể hiện tương tự bản vẽ GFP001"
    },
    {
        "id": "ferrule_gfc027",
        "topic": "Xác nhận số lượng 4 ferrule F20Z trên cột GFC027",
        "keywords": ["4/f20z?"],
        "category": "Cột (Columns)",
        "force_matched": False,
        "action_note": "Xác nhận lại số lượng và chủng loại ferrule F20Z trên cột GFC027"
    }
]


def normalize_content(text):
    """Chuẩn hóa chuỗi văn bản để so sánh nội dung trùng lặp."""
    if not text:
        return ""
    s = re.sub(r'[\r\n\t]+', ' ', str(text)).strip().lower()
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
    # 1. Phát hiện chủ đề (Topic Matching)
    for rec in raw_records:
        norm_txt = normalize_content(rec["content"])
        rec["matched_topic"] = None
        rec["is_matched"] = False

        for topic in TECH_TOPICS:
            if topic["id"] == "gfp023_query" and rec["element"] == "GFP023":
                rec["matched_topic"] = topic
                break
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

    # Đánh dấu trùng khớp: có từ 2 tư vấn tham gia HOẶC có cờ force_matched (chỉ định phối hợp liên tư vấn)
    matched_topic_ids = set()
    for topic in TECH_TOPICS:
        t_id = topic["id"]
        c_set = topic_consultants.get(t_id, set())
        if len(c_set) >= 2 or (topic.get("force_matched", False) and len(c_set) >= 1):
            matched_topic_ids.add(t_id)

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
    # Đánh lại STT liên tục
    for idx, r in enumerate(sorted_raw_records, 1):
        r["stt"] = idx

    # 3. Gom nhóm theo Hạng mục (Tấm tường, Cột, Layout)
    def group_by_category(records, filter_func):
        cat_records = [r for r in records if filter_func(r)]
        grouped = defaultdict(list)
        for r in cat_records:
            # Nếu thuộc crane_capacity, gom toàn bộ vào 1 nhóm template
            if r["matched_topic"] and r["matched_topic"]["id"] == "crane_capacity":
                norm_key = "topic:crane_capacity"
            elif r["matched_topic"] and r["matched_topic"]["id"] == "bop_footing_rl":
                norm_key = "topic:bop_footing_rl"
            elif r["matched_topic"] and r["matched_topic"]["id"] == "single_lifter_top":
                norm_key = "topic:single_lifter_top"
            else:
                norm_key = normalize_content(r["content"])
            grouped[norm_key].append(r)

        result_rows = []
        for norm_key, items in grouped.items():
            first = items[0]
            elements = sorted(list(set(it["element"] for it in items)))
            elem_summary = ", ".join(elements) if len(elements) <= 4 else f"{elements[0]} ~ {elements[-1]} ({len(elements)} cấu kiện)"
            consultants = sorted(list(set(it["consultant"] for it in items)))
            authors = sorted(list(set(it["author"] for it in items)))

            has_match = any(it["is_matched"] for it in items)

            # Nội dung hiển thị
            if norm_key == "topic:crane_capacity":
                disp_content = "Khối lượng tấm tường vượt sức nâng cẩu tháp tại vị trí lắp đặt (TC2 J280 / TC1 J438) - Rà soát chi tiết tải trọng từng tấm"
            elif norm_key == "topic:bop_footing_rl":
                disp_content = "Cao độ chân tấm B.O.P +5.320: Xác nhận đặt trên dầm móng BG&E GB4 (RL 5.300 + 20) hay trên sàn Kiến trúc SSL 5.580 (A-5502)"
            elif norm_key == "topic:single_lifter_top":
                disp_content = "Bố trí 1 lifter đỉnh cột theo tiêu chuẩn Hunter Precast (Single lifter on top)"
            else:
                disp_content = first["content"]

            result_rows.append({
                "content": disp_content,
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
                   "DOWEL" in r["element"].upper() or "OVERLAY" in r["file_name"].upper() or
                   "DỰ ÁN CHUNG" in r["element"].upper() or "GENERAL" in r["element"].upper())
    )

    # 4. Xây dựng Bảng Master cho Sheet 1 Tổng Hợp Toàn Bộ
    master_rows = []
    processed_records = set()

    # 4.1. Thêm các topic trùng khớp giữa các bên (Tô màu vàng)
    for topic in TECH_TOPICS:
        t_id = topic["id"]
        if t_id in matched_topic_ids:
            recs = [r for r in raw_records if r["matched_topic"] and r["matched_topic"]["id"] == t_id]
            if not recs:
                continue
            for r in recs:
                processed_records.add(id(r))

            cons_set = sorted(list(set(r["consultant"] for r in recs)))
            elems = sorted(list(set(r["element"] for r in recs if r["element"])))
            elem_text = ", ".join(elems) if len(elems) <= 4 else f"{elems[0]} ~ {elems[-1]} ({len(elems)} cấu kiện)"

            # Chi tiết ý kiến từng bên
            detail_lines = []
            for c in cons_set:
                c_recs = [r for r in recs if r["consultant"] == c]
                sample_txt = c_recs[0]["content"].replace('\n', ' ')
                if len(sample_txt) > 95:
                    sample_txt = sample_txt[:95] + "..."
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

    # 4.2. Thêm các topic độc lập đã gom nhóm theo TECH_TOPICS (như crane_capacity, panel_dimensions_levels...)
    for topic in TECH_TOPICS:
        t_id = topic["id"]
        if t_id not in matched_topic_ids:
            recs = [r for r in raw_records if r["matched_topic"] and r["matched_topic"]["id"] == t_id and id(r) not in processed_records]
            if not recs:
                continue
            for r in recs:
                processed_records.add(id(r))

            cons_set = sorted(list(set(r["consultant"] for r in recs)))
            elems = sorted(list(set(r["element"] for r in recs if r["element"])))
            elem_text = ", ".join(elems) if len(elems) <= 4 else f"{elems[0]} ~ {elems[-1]} ({len(elems)} cấu kiện)"

            detail_lines = []
            for c in cons_set:
                c_recs = [r for r in recs if r["consultant"] == c]
                sample_txt = c_recs[0]["content"].replace('\n', ' ')
                if len(sample_txt) > 110:
                    sample_txt = sample_txt[:110] + "..."
                author_sample = c_recs[0]["author"]
                detail_lines.append(f"• {c} ({author_sample}): '{sample_txt}'")

            master_rows.append({
                "category": topic["category"],
                "target_elements": elem_text,
                "elem_count": len(elems) if elems else len(recs),
                "consultants": " & ".join(cons_set),
                "summary_topic": topic["topic"],
                "detail_consultants": "\n".join(detail_lines),
                "is_matched": False,
                "match_label": "Độc lập",
                "action_note": topic["action_note"]
            })

    # 4.3. Các ghi chú độc lập còn lại chưa vào topic
    remaining_recs = [r for r in raw_records if id(r) not in processed_records]
    grouped_rem = defaultdict(list)
    for r in remaining_recs:
        norm = normalize_content(r["content"])
        grouped_rem[norm].append(r)

    sorted_rem_groups = sorted(
        grouped_rem.values(),
        key=lambda grp: (
            0 if "HUNTER" in grp[0]["consultant"].upper() else (1 if "GWH" in grp[0]["consultant"].upper() else 2),
            -len(grp)
        )
    )

    for grp in sorted_rem_groups:
        first = grp[0]
        elems = sorted(list(set(r["element"] for r in grp if r["element"])))
        elem_text = ", ".join(elems) if len(elems) <= 3 else f"{elems[0]} ~ {elems[-1]} ({len(elems)} cấu kiện)"

        category = "Dự Án Chung"
        if "GFC" in elem_text or "COLUMN" in first["file_name"].upper():
            category = "Cột (Columns)"
        elif "GFP" in elem_text or "PANEL" in first["file_name"].upper():
            category = "Tấm Tường (Panels)"
        elif "LAYOUT" in first["file_name"].upper() or "MARKING" in first["file_name"].upper() or "OVERLAY" in first["file_name"].upper():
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
