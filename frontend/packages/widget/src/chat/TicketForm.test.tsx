import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/preact";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { TicketForm, validateTicket } from "./TicketForm";

const API = "http://api.test";

function fill(label: string, value: string) {
  fireEvent.input(screen.getByRole("textbox", { name: label }), { target: { value } });
}

describe("validateTicket", () => {
  it("Applies_backend_rules", () => {
    expect(validateTicket({ hoTen: "  ", lienHe: "0912345678", lyDo: "" }).hoTen).toBe("Vui lòng nhập họ tên.");
    expect(validateTicket({ hoTen: "a".repeat(101), lienHe: "0912345678", lyDo: "" }).hoTen).toBe(
      "Họ tên tối đa 100 ký tự.",
    );
    expect(validateTicket({ hoTen: ` ${"a".repeat(100)} `, lienHe: "0912345678", lyDo: "" })).toEqual({});
    for (const ok of ["a@b.vn", " ten.ho@tdmu.edu.vn ", "0912345678", "09123456789", "+84912345678", "0912 345 678", "091.234.5678", "091-234-5678"])
      expect(validateTicket({ hoTen: "An", lienHe: ok, lyDo: "" }).lienHe).toBeUndefined();
    for (const bad of ["", "abc", "a@b", "a b@c.vn", "091234567", "091234567890", "84912345678", "+8491234567a"])
      expect(validateTicket({ hoTen: "An", lienHe: bad, lyDo: "" }).lienHe).toBe(
        "Số điện thoại hoặc email không hợp lệ.",
      );
    expect(validateTicket({ hoTen: "An", lienHe: "a@b.vn", lyDo: "x".repeat(501) }).lyDo).toBe(
      "Nội dung tối đa 500 ký tự.",
    );
    expect(validateTicket({ hoTen: "An", lienHe: "a@b.vn", lyDo: ` ${"x".repeat(500)} ` })).toEqual({});
  });

  it("Rejects_contact_longer_than_254_like_backend", () => {
    const at254 = `${"a".repeat(249)}@b.vn`;
    expect(at254).toHaveLength(254);
    expect(validateTicket({ hoTen: "An", lienHe: ` ${at254} `, lyDo: "" }).lienHe).toBeUndefined();
    expect(validateTicket({ hoTen: "An", lienHe: `a${at254}`, lyDo: "" }).lienHe).toBe(
      "Số điện thoại hoặc email không hợp lệ.",
    );
  });
});

describe("TicketForm", () => {
  it("Ticket_form_validates_and_submits", async () => {
    let body: unknown;
    let calls = 0;
    server.use(
      http.post(`${API}/api/tickets`, async ({ request }) => {
        calls++;
        body = await request.json();
        return HttpResponse.json({ id: "t1" }, { status: 201 });
      }),
    );
    render(<TicketForm apiBase={API} conversationId="c1" onClose={vi.fn()} />);

    fireEvent.click(screen.getByRole("button", { name: "Gửi yêu cầu" }));
    expect(screen.getByText("Vui lòng nhập họ tên.")).toBeInTheDocument();
    expect(screen.getByText("Số điện thoại hoặc email không hợp lệ.")).toBeInTheDocument();
    expect(calls).toBe(0);

    fill("Họ tên", "  Nguyễn Văn An ");
    fill("Số điện thoại hoặc email", "abc");
    fireEvent.click(screen.getByRole("button", { name: "Gửi yêu cầu" }));
    expect(screen.queryByText("Vui lòng nhập họ tên.")).toBeNull();
    expect(screen.getByText("Số điện thoại hoặc email không hợp lệ.")).toBeInTheDocument();
    expect(calls).toBe(0);

    fill("Số điện thoại hoặc email", " 0912 345 678 ");
    fill("Nội dung cần tư vấn (không bắt buộc)", "  Hỏi về học bổng  ");
    fireEvent.click(screen.getByRole("button", { name: "Gửi yêu cầu" }));
    expect(await screen.findByText("Đã gửi. Cán bộ tuyển sinh sẽ liên hệ bạn sớm.")).toBeInTheDocument();
    expect(calls).toBe(1);
    expect(body).toEqual({
      conversationId: "c1",
      hoTen: "Nguyễn Văn An",
      lienHe: "0912 345 678",
      lyDo: "Hỏi về học bổng",
    });
  });

  it("Ticket_omits_empty_reason_and_null_conversation", async () => {
    let body: unknown;
    server.use(
      http.post(`${API}/api/tickets`, async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 201 });
      }),
    );
    render(<TicketForm apiBase={API} conversationId={null} onClose={vi.fn()} />);
    fill("Họ tên", "An");
    fill("Số điện thoại hoặc email", "an@tdmu.edu.vn");
    fireEvent.click(screen.getByRole("button", { name: "Gửi yêu cầu" }));
    expect(await screen.findByText("Đã gửi. Cán bộ tuyển sinh sẽ liên hệ bạn sớm.")).toBeInTheDocument();
    expect(body).toEqual({ hoTen: "An", lienHe: "an@tdmu.edu.vn" });
  });

  it("Ticket_server_error_shows_title", async () => {
    server.use(
      http.post(`${API}/api/tickets`, () =>
        HttpResponse.json({ title: "Thông tin liên hệ không hợp lệ." }, { status: 400 }),
      ),
    );
    render(<TicketForm apiBase={API} conversationId="c1" onClose={vi.fn()} />);
    fill("Họ tên", "An");
    fill("Số điện thoại hoặc email", "an@tdmu.edu.vn");
    fireEvent.click(screen.getByRole("button", { name: "Gửi yêu cầu" }));
    expect(await screen.findByText("Thông tin liên hệ không hợp lệ.")).toBeInTheDocument();
    expect(screen.queryByText("Đã gửi. Cán bộ tuyển sinh sẽ liên hệ bạn sớm.")).toBeNull();
    // Vẫn ở form để sửa lại.
    expect(screen.getByRole("button", { name: "Gửi yêu cầu" })).toBeEnabled();

    server.use(http.post(`${API}/api/tickets`, () => HttpResponse.error()));
    fireEvent.click(screen.getByRole("button", { name: "Gửi yêu cầu" }));
    expect(await screen.findByText("Không kết nối được máy chủ, bạn thử lại sau nhé.")).toBeInTheDocument();
  });

  it("Cancel_calls_on_close", () => {
    const onClose = vi.fn();
    render(<TicketForm apiBase={API} conversationId={null} onClose={onClose} />);
    fireEvent.click(screen.getByRole("button", { name: "Hủy" }));
    expect(onClose).toHaveBeenCalled();
  });
});
