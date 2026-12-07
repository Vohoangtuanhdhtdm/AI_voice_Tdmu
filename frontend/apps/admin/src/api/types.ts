export type DonViHocPhi = "TinChi" | "Nam" | "HocKy";

interface Nguon {
  nguonTen?: string | null;
  nguonUrl?: string | null;
}

export interface MuaTuyenSinhDto extends Nguon {
  logicalId?: string | null;
  nam?: number | null;
  laHienTai?: boolean | null;
}

export interface NganhDto extends Nguon {
  logicalId?: string | null;
  maNganh?: string | null;
  ten?: string | null;
  tenGoiKhac?: string[] | null;
  donVi?: string | null;
  moTaNgan?: string | null;
  conTuyen?: boolean | null;
}

export interface PhuongThucDto extends Nguon {
  logicalId?: string | null;
  ma?: string | null;
  ten?: string | null;
  moTa?: string | null;
  thangDiem?: number | null;
}

export interface ToHopDto extends Nguon {
  logicalId?: string | null;
  ma?: string | null;
  mon?: string[] | null;
  cachDoc?: string | null;
}

export interface NganhToHopDto extends Nguon {
  logicalId?: string | null;
  nganhLid?: string | null;
  nam?: number | null;
  toHopLid?: string | null;
}

export interface DiemChuanDto extends Nguon {
  logicalId?: string | null;
  nganhLid?: string | null;
  nam?: number | null;
  phuongThucLid?: string | null;
  diem?: number | null;
  ghiChu?: string | null;
}

export interface ChiTieuDto extends Nguon {
  logicalId?: string | null;
  nganhLid?: string | null;
  nam?: number | null;
  phuongThucLid?: string | null;
  soLuong?: number | null;
}

export interface HocPhiDto extends Nguon {
  logicalId?: string | null;
  nganhLid?: string | null;
  nam?: number | null;
  muc?: number | null;
  donVi?: DonViHocPhi | null;
  ghiChu?: string | null;
}

export interface MocThoiGianDto extends Nguon {
  logicalId?: string | null;
  nam?: number | null;
  tenMoc?: string | null;
  batDau?: string | null; // ISO 8601
  ketThuc?: string | null; // ISO 8601
  phuongThucLid?: string | null;
  moTa?: string | null;
}

export interface FaqDto extends Nguon {
  logicalId?: string | null;
  cauHoi?: string | null;
  cachHoiKhac?: string[] | null;
  traLoi?: string | null;
  chuDe?: string | null;
}

export interface Release {
  id: string;
  soHieu: number;
  ghiChu: string;
  taoBoi: string;
  taoLuc: string;
  isActive: boolean;
}

export interface DiffItem {
  entity: string;
  logicalId: string;
  kind: "Added" | "Modified" | "Removed";
  label: string;
}

export interface ReleaseDiff {
  items: DiffItem[];
}

export interface ImportRow {
  rowNumber: number;
  values: Record<string, string | null>;
  errors: string[];
}

export interface ImportPreview {
  kind: string;
  rows: ImportRow[];
  validCount: number;
  errorCount: number;
}

export interface ImportResult {
  inserted: number;
  updated: number;
}

export interface LoginResponse {
  accessToken: string;
  expiresAt: string;
}

export type TrangThaiTaiLieu = "ChoXuLy" | "DangXuLy" | "Xong" | "ThatBai";

export interface TaiLieuDto {
  logicalId: string;
  tieuDe: string;
  tenFileGoc: string;
  namApDung: number | null;
  trangThai: TrangThaiTaiLieu;
  loi: string | null;
  soDoan: number | null;
  capNhatLuc: string;
  nguonTen: string | null;
  nguonUrl: string | null;
}

export interface ConversationListItem {
  id: string;
  kenhDauTien: string;
  batDau: string;
  soTin: number;
  cauHoiDau: string | null;
  coDanhGiaXau: boolean;
  coKhongTimThay: boolean;
  coTicket: boolean;
}

export interface ConversationList {
  items: ConversationListItem[];
  total: number;
}

export interface ToolCallView {
  name: string;
  args?: unknown;
  ket_qua?: string | null;
}

export interface MessageView {
  id: string;
  vaiTro: "user" | "assistant";
  kenh: string;
  noiDung: string;
  toolCalls: ToolCallView[] | null;
  latencyMs: Record<string, unknown> | null;
  danhGia: -1 | 0 | 1;
  coLoi: boolean;
  taoLuc: string;
}

export type TicketStatus = "moi" | "dang_xu_ly" | "xong";

export interface TicketList {
  items: TicketView[];
  total: number;
}

export interface TicketView {
  id: string;
  conversationId: string | null;
  hoTen: string;
  lienHe: string;
  lyDo: string;
  trangThai: string;
  taoLuc: string;
}

export interface ConversationDetail {
  id: string;
  kenhDauTien: string;
  batDau: string;
  userAgent: string | null;
  dongYGiongNoi: boolean;
  messages: MessageView[];
  tickets: TicketView[];
}
