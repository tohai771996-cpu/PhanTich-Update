# -*- coding: utf-8 -*-
"""
matcher.py - Phân tích tên file và tự động ghép cặp bản vẽ Cũ / Mới
"""
import os
import re
import difflib

# Các mẫu Regex nhận diện Revision thường gặp trong bản vẽ CAD/BIM
REVISION_PATTERNS = [
    # _RevA, -Rev01, _REV-B, .Rev.C
    r'[\s_\-\.](?:rev|revision)[\s_\-\.]*[a-z0-9]+',
    # _R01, -R1, _rA
    r'[\s_\-\.]r[\s_\-\.]*[0-9a-z]+',
    # _v1, -v02, .v3
    r'[\s_\-\.]v[\s_\-\.]*[0-9]+',
    # [Rev A], (Rev 1), [R02]
    r'[\s_\-\.]*\[(?:rev|r)?[\s_\-\.]*[a-z0-9]+\]',
    r'[\s_\-\.]*\((?:rev|r)?[\s_\-\.]*[a-z0-9]+\)',
]

def clean_drawing_name(filename):
    """
    Chuẩn hóa tên bản vẽ bằng cách bóc tách phần mở rộng và các ký hiệu Revision.
    Ví dụ:
      'KT-01_RevA.pdf' -> 'KT-01'
      'STR-100-R2.pdf' -> 'STR-100'
      'HVAC_P01 [Rev 02].pdf' -> 'HVAC_P01'
    """
    name, _ = os.path.splitext(filename)
    original_clean = name.strip()

    # Thử từng pattern để loại bỏ revision ở đuôi tên file
    for pat in REVISION_PATTERNS:
        # Tìm match ở cuối chuỗi hoặc phân tách rõ ràng
        name = re.sub(pat + r'$', '', name, flags=re.IGNORECASE)

    # Loại bỏ các ký tự phân tách thừa ở đuôi sau khi cắt revision (_ - . space)
    cleaned = re.sub(r'[\s_\-\.]+$', '', name).strip().upper()
    return cleaned if cleaned else original_clean.upper()


def find_drawing_pairs(old_folder, new_folder):
    """
    Quét 2 thư mục và ghép cặp các file PDF tương ứng.
    
    Returns:
        pairs (list of dict):
            [
                {
                    "base_name": "KT-01",
                    "old_file": "KT-01_RevA.pdf",
                    "new_file": "KT-01_RevB.pdf",
                    "old_path": "...",
                    "new_path": "...",
                    "status": "Matched"
                }, ...
            ]
        unmatched_old (list of str): Danh sách file cũ chưa có cặp
        unmatched_new (list of str): Danh sách file mới chưa có cặp
    """
    if not os.path.isdir(old_folder) or not os.path.isdir(new_folder):
        return [], [], []

    old_files = [f for f in os.listdir(old_folder) if f.lower().endswith('.pdf') and not f.startswith('~$')]
    new_files = [f for f in os.listdir(new_folder) if f.lower().endswith('.pdf') and not f.startswith('~$')]

    pairs = []
    used_old = set()
    used_new = set()

    # Bước 1: Ghép cặp tuyệt đối theo tên file giống hệt nhau 100%
    new_file_map_exact = {f.lower(): f for f in new_files}
    for old_f in old_files:
        low_old = old_f.lower()
        if low_old in new_file_map_exact:
            new_f = new_file_map_exact[low_old]
            pairs.append({
                "base_name": clean_drawing_name(old_f),
                "old_file": old_f,
                "new_file": new_f,
                "old_path": os.path.join(old_folder, old_f),
                "new_path": os.path.join(new_folder, new_f),
                "match_type": "Exact Filename"
            })
            used_old.add(old_f)
            used_new.add(new_f)

    # Bước 2: Ghép cặp thông minh theo Base Name (đã bóc tách Revision)
    # Gom nhóm các file mới còn lại theo base_name
    remaining_new = [f for f in new_files if f not in used_new]
    new_by_base = {}
    for nf in remaining_new:
        b = clean_drawing_name(nf)
        new_by_base.setdefault(b, []).append(nf)

    remaining_old = [f for f in old_files if f not in used_old]
    for of in remaining_old:
        b_old = clean_drawing_name(of)
        if b_old in new_by_base and len(new_by_base[b_old]) > 0:
            nf = new_by_base[b_old].pop(0)
            pairs.append({
                "base_name": b_old,
                "old_file": of,
                "new_file": nf,
                "old_path": os.path.join(old_folder, of),
                "new_path": os.path.join(new_folder, nf),
                "match_type": "Revision Match"
            })
            used_old.add(of)
            used_new.add(nf)

    # Bước 3: Fuzzy matching cho các file còn lại (độ tương đồng cao > 80%)
    remaining_old = [f for f in old_files if f not in used_old]
    remaining_new = [f for f in new_files if f not in used_new]

    for of in remaining_old:
        base_of = clean_drawing_name(of)
        best_matches = difflib.get_close_matches(
            base_of, 
            [clean_drawing_name(nf) for nf in remaining_new], 
            n=1, 
            cutoff=0.80
        )
        if best_matches:
            target_base = best_matches[0]
            # Tìm file new tương ứng
            for nf in remaining_new:
                if clean_drawing_name(nf) == target_base and nf not in used_new:
                    pairs.append({
                        "base_name": f"{base_of} ≈ {target_base}",
                        "old_file": of,
                        "new_file": nf,
                        "old_path": os.path.join(old_folder, of),
                        "new_path": os.path.join(new_folder, nf),
                        "match_type": "Fuzzy Match"
                    })
                    used_old.add(of)
                    used_new.add(nf)
                    remaining_new.remove(nf)
                    break

    unmatched_old = [f for f in old_files if f not in used_old]
    unmatched_new = [f for f in new_files if f not in used_new]

    # Sắp xếp danh sách pairs theo base_name
    pairs.sort(key=lambda x: x["base_name"])

    return pairs, unmatched_old, unmatched_new
