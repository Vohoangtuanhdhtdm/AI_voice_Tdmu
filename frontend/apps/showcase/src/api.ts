import { config } from "./config";

export type DonViHocPhi = "TinChi" | "Nam" | "HocKy";

export interface NganhView {
  maNganh: string;
  ten: string;
  donVi: string | null;
  moTaNgan: string | null;
  conTuyen: boolean;
}
export interface ToHopView {
  ma: string;
  mon: string[];
  cachDoc: string | null;
  nguonTen: string | null;
  nguonUrl: string | null;
}
export interface DiemChuanView {
  phuongThucMa: string;
  phuongThucTen: string;
  thangDiem: number;
  diem: number;
  ghiChu: string | null;
  nguonTen: string | null;
  nguonUrl: string | null;
}
export interface ChiTieuView {
  phuongThucTen: string | null;
  soLuong: number;
  nguonTen: string | null;
  nguonUrl: string | null;
}
export interface HocPhiView {
  muc: number;
  donVi: DonViHocPhi;
  ghiChu: string | null;
  apDungChung: boolean;
  nguonTen: string | null;
  nguonUrl: string | null;
}
export interface NganhDetailView {
  nganh: NganhView;
  nam: number | null;
  toHop: ToHopView[];
  diemChuan: DiemChuanView[];
  chiTieu: ChiTieuView[];
  hocPhi: HocPhiView[];
}

export async function fetchNganhList(): Promise<NganhView[]> {
  const res = await fetch(`${config.apiBase}/api/public/nganh`);
  if (!res.ok) throw new Error(`Lỗi tải danh sách ngành (${res.status})`);
  return res.json();
}

export async function fetchNganh(ma: string): Promise<NganhDetailView | null> {
  const res = await fetch(`${config.apiBase}/api/public/nganh/${encodeURIComponent(ma)}`);
  if (res.status === 404) return null;
  if (!res.ok) throw new Error(`Lỗi tải ngành (${res.status})`);
  return res.json();
}
