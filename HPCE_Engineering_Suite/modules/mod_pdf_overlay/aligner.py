# -*- coding: utf-8 -*-
"""
aligner.py - Tự động tìm kiếm điểm tương đồng và căn chỉnh hình học (Auto-Alignment)
sử dụng OpenCV SIFT & RANSAC Affine Transform
"""
import math
import cv2
import numpy as np

def align_drawings(img_old, img_new, auto_align=True):
    """
    Căn chỉnh bản vẽ Cũ đè khít lên bản vẽ Mới.
    
    Args:
        img_old (np.ndarray): Ảnh BGR của bản vẽ cũ
        img_new (np.ndarray): Ảnh BGR của bản vẽ mới
        auto_align (bool): Nếu False, giữ nguyên tọa độ gốc (chỉ pad/crop về cùng size)
        
    Returns:
        warped_old (np.ndarray): Ảnh bản vẽ cũ đã được nắn chỉnh theo khung của bản vẽ mới
        align_info (dict): Thông tin về độ dịch chuyển (dx, dy, rotation, scale, inliers)
    """
    h_new, w_new = img_new.shape[:2]
    h_old, w_old = img_old.shape[:2]

    # Nếu tắt auto-align hoặc 2 ảnh hoàn toàn giống kích thước và không cần chỉnh
    if not auto_align:
        # Nếu khác kích thước, tạo ảnh nền trắng kích thước mới và dán vào góc trên-trái
        if (h_old, w_old) == (h_new, w_new):
            return img_old.copy(), {"status": "Manual/Identity", "dx": 0, "dy": 0, "angle": 0, "scale": 1.0}
        
        warped = np.full((h_new, w_new, 3), 255, dtype=np.uint8)
        copy_h = min(h_old, h_new)
        copy_w = min(w_old, w_new)
        warped[:copy_h, :copy_w] = img_old[:copy_h, :copy_w]
        return warped, {"status": "Direct Crop/Pad", "dx": 0, "dy": 0, "angle": 0, "scale": 1.0}

    # 1. Chuyển sang ảnh xám để tìm đặc trưng
    gray_old = cv2.cvtColor(img_old, cv2.COLOR_BGR2GRAY)
    gray_new = cv2.cvtColor(img_new, cv2.COLOR_BGR2GRAY)

    # 2. Để tối ưu tốc độ và bộ nhớ khi bản vẽ lớn (> 3000px), tính ma trận trên ảnh thu nhỏ
    max_dim = 2500
    scale_old = min(1.0, max_dim / float(max(h_old, w_old)))
    scale_new = min(1.0, max_dim / float(max(h_new, w_new)))

    if scale_old < 1.0:
        s_gray_old = cv2.resize(gray_old, (int(w_old * scale_old), int(h_old * scale_old)), interpolation=cv2.INTER_AREA)
    else:
        s_gray_old = gray_old

    if scale_new < 1.0:
        s_gray_new = cv2.resize(gray_new, (int(w_new * scale_new), int(h_new * scale_new)), interpolation=cv2.INTER_AREA)
    else:
        s_gray_new = gray_new

    # 3. Khởi tạo thuật toán SIFT để tìm điểm đặc trưng
    # SIFT là thuật toán chính xác nhất cho các góc nét bản vẽ kỹ thuật CAD/BIM
    sift = cv2.SIFT_create(nfeatures=6000)
    kp_old, des_old = sift.detectAndCompute(s_gray_old, None)
    kp_new, des_new = sift.detectAndCompute(s_gray_new, None)

    # Nếu không tìm thấy đủ điểm đặc trưng (ví dụ trang trắng), fallback về Identity
    if des_old is None or des_new is None or len(kp_old) < 10 or len(kp_new) < 10:
        warped = np.full((h_new, w_new, 3), 255, dtype=np.uint8)
        copy_h = min(h_old, h_new)
        copy_w = min(w_old, w_new)
        warped[:copy_h, :copy_w] = img_old[:copy_h, :copy_w]
        return warped, {"status": "Fallback (Low Features)", "dx": 0, "dy": 0, "angle": 0, "scale": 1.0, "inliers": 0}

    # 4. Khớp đặc trưng bằng FLANN Matcher
    index_params = dict(algorithm=1, trees=5)  # FLANN KDTree
    search_params = dict(checks=50)
    flann = cv2.FlannBasedMatcher(index_params, search_params)

    try:
        matches = flann.knnMatch(des_old, des_new, k=2)
    except Exception:
        # Fallback về BFMatcher nếu FLANN lỗi
        bf = cv2.BFMatcher(cv2.NORM_L2)
        matches = bf.knnMatch(des_old, des_new, k=2)

    # Áp dụng Lowe's ratio test để lọc match chuẩn xác (tỷ lệ 0.75)
    good_matches = []
    for m_tuple in matches:
        if len(m_tuple) == 2:
            m, n = m_tuple
            if m.distance < 0.75 * n.distance:
                good_matches.append(m)

    # Cần tối thiểu 8 điểm khớp chất lượng cao
    if len(good_matches) < 8:
        warped = np.full((h_new, w_new, 3), 255, dtype=np.uint8)
        copy_h = min(h_old, h_new)
        copy_w = min(w_old, w_new)
        warped[:copy_h, :copy_w] = img_old[:copy_h, :copy_w]
        return warped, {"status": "Fallback (Insufficient Matches)", "dx": 0, "dy": 0, "angle": 0, "scale": 1.0, "inliers": len(good_matches)}

    # Lấy tọa độ các điểm tương ứng trên ảnh gốc (đã quy đổi lại theo scale thực)
    pts_old = np.float32([kp_old[m.queryIdx].pt for m in good_matches]).reshape(-1, 2)
    pts_new = np.float32([kp_new[m.trainIdx].pt for m in good_matches]).reshape(-1, 2)

    pts_old[:, 0] /= scale_old
    pts_old[:, 1] /= scale_old

    pts_new[:, 0] /= scale_new
    pts_new[:, 1] /= scale_new

    # 5. Dùng cv2.estimateAffinePartial2D (Rotation + Translation + Uniform Scale) kết hợp RANSAC
    # Đây là điểm mấu chốt: KHÔNG dùng Homography vì Homography sẽ gây méo phối cảnh (keystoning).
    # Bản vẽ kỹ thuật 2D chỉ có thể bị lệch trục X/Y, góc xoay hoặc tỷ lệ.
    M_affine, inliers = cv2.estimateAffinePartial2D(
        pts_old, 
        pts_new, 
        method=cv2.RANSAC, 
        ransacReprojThreshold=5.0,
        maxIters=2000,
        confidence=0.99
    )

    if M_affine is None or inliers is None or np.sum(inliers) < 6:
        # Nếu Affine Partial thất bại, thử estimateAffine2D đầy đủ
        M_affine, inliers = cv2.estimateAffine2D(
            pts_old, 
            pts_new, 
            method=cv2.RANSAC, 
            ransacReprojThreshold=6.0
        )

    num_inliers = int(np.sum(inliers)) if inliers is not None else 0

    if M_affine is None or num_inliers < 6:
        warped = np.full((h_new, w_new, 3), 255, dtype=np.uint8)
        copy_h = min(h_old, h_new)
        copy_w = min(w_old, w_new)
        warped[:copy_h, :copy_w] = img_old[:copy_h, :copy_w]
        return warped, {"status": "Fallback (RANSAC Failed)", "dx": 0, "dy": 0, "angle": 0, "scale": 1.0, "inliers": num_inliers}

    # Bóc tách thông số hình học từ ma trận M [ [a, b, tx], [c, d, ty] ]
    a, b, tx = M_affine[0]
    c, d, ty = M_affine[1]
    scale_x = math.sqrt(a * a + c * c)
    scale_y = math.sqrt(b * b + d * d)
    calc_scale = (scale_x + scale_y) / 2.0
    calc_angle = math.degrees(math.atan2(c, a))

    # 6. Biến đổi Warp ảnh bản vẽ cũ về hệ quy chiếu của bản vẽ mới
    # Đặt màu biên ngoài là TRẮNG (255, 255, 255) đại diện cho giấy trắng
    warped_old = cv2.warpAffine(
        img_old, 
        M_affine, 
        (w_new, h_new), 
        flags=cv2.INTER_LINEAR,
        borderMode=cv2.BORDER_CONSTANT, 
        borderValue=(255, 255, 255)
    )

    align_info = {
        "status": "Success",
        "dx": round(float(tx), 2),
        "dy": round(float(ty), 2),
        "angle": round(float(calc_angle), 3),
        "scale": round(float(calc_scale), 4),
        "inliers": num_inliers,
        "total_matches": len(good_matches)
    }

    return warped_old, align_info
