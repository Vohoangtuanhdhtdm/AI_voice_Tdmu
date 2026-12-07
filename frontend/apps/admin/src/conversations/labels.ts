import type { TicketStatus } from "../api/types";

export const KENH_LABELS: Record<string, string> = { chat: "Chat", live: "Giọng nói" };

export const TOOL_LABELS: Record<string, string> = {
  tim_nganh: "Tìm ngành",
  tra_diem_chuan: "Điểm chuẩn",
  tra_chi_tieu: "Chỉ tiêu",
  tra_to_hop: "Tổ hợp",
  tra_hoc_phi: "Học phí",
  tra_lich_tuyen_sinh: "Lịch tuyển sinh",
  tim_kiem_tri_thuc: "Tìm trong tài liệu",
  chuyen_tiep_can_bo: "Chuyển cán bộ",
};

export const toolLabel = (name: string): string => TOOL_LABELS[name] ?? name;

export const kenhLabel = (kenh: string): string => KENH_LABELS[kenh] ?? kenh;

export const TICKET_STATUS_LABELS: Record<TicketStatus, string> = { moi: "Mới", dang_xu_ly: "Đang xử lý", xong: "Xong" };
