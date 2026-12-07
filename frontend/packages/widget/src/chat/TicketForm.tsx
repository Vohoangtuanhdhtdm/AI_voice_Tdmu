import { useState } from "preact/hooks";
import type { JSX } from "preact";
import { createTicket } from "../api";

// Cùng quy tắc với backend (Task 6, POST /api/tickets).
const EMAIL_RE = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;
const PHONE_RE = /^(\+84|0)[0-9]{9,10}$/;
const MAX_CONTACT_LENGTH = 254;
export const SUCCESS_TEXT = "Đã gửi. Cán bộ tuyển sinh sẽ liên hệ bạn sớm.";

export type TicketInput = { hoTen: string; lienHe: string; lyDo: string };
export type TicketErrors = Partial<Record<keyof TicketInput, string>>;

export function isValidContact(raw: string): boolean {
  const v = raw.trim();
  if (v.length > MAX_CONTACT_LENGTH) return false;
  if (EMAIL_RE.test(v)) return true;
  return PHONE_RE.test(v.replace(/[\s.-]/g, ""));
}

export function validateTicket(input: TicketInput): TicketErrors {
  const errors: TicketErrors = {};
  const hoTen = input.hoTen.trim();
  if (hoTen.length === 0) errors.hoTen = "Vui lòng nhập họ tên.";
  else if (hoTen.length > 100) errors.hoTen = "Họ tên tối đa 100 ký tự.";
  if (!isValidContact(input.lienHe)) errors.lienHe = "Số điện thoại hoặc email không hợp lệ.";
  if (input.lyDo.trim().length > 500) errors.lyDo = "Nội dung tối đa 500 ký tự.";
  return errors;
}

export function TicketForm(props: { apiBase: string; conversationId: string | null; onClose(): void }): JSX.Element {
  const [values, setValues] = useState<TicketInput>({ hoTen: "", lienHe: "", lyDo: "" });
  const [errors, setErrors] = useState<TicketErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [done, setDone] = useState(false);

  const set = (key: keyof TicketInput) => (e: JSX.TargetedEvent<HTMLInputElement | HTMLTextAreaElement>) => {
    const value = e.currentTarget.value;
    setValues((v) => ({ ...v, [key]: value }));
  };

  async function onSubmit(e: Event) {
    e.preventDefault();
    if (submitting) return;
    const errs = validateTicket(values);
    setErrors(errs);
    setServerError(null);
    if (Object.keys(errs).length > 0) return;
    setSubmitting(true);
    try {
      const lyDo = values.lyDo.trim();
      await createTicket(props.apiBase, {
        conversationId: props.conversationId,
        hoTen: values.hoTen.trim(),
        lienHe: values.lienHe.trim(),
        ...(lyDo ? { lyDo } : {}),
      });
      setDone(true);
    } catch (err) {
      setServerError(err instanceof Error ? err.message : String(err));
    } finally {
      setSubmitting(false);
    }
  }

  if (done) {
    return (
      <div class="ticket">
        <p class="ticket-success" role="status">
          {SUCCESS_TEXT}
        </p>
        <button type="button" class="btn" onClick={props.onClose}>
          Đóng
        </button>
      </div>
    );
  }

  return (
    <form class="ticket" onSubmit={onSubmit} noValidate>
      <p class="ticket-title">Gặp cán bộ tư vấn</p>
      <Field id="tdmu-ticket-hoten" label="Họ tên" error={errors.hoTen}>
        <input
          id="tdmu-ticket-hoten"
          type="text"
          autoComplete="name"
          value={values.hoTen}
          onInput={set("hoTen")}
          aria-invalid={errors.hoTen ? "true" : undefined}
        />
      </Field>
      <Field id="tdmu-ticket-lienhe" label="Số điện thoại hoặc email" error={errors.lienHe}>
        <input
          id="tdmu-ticket-lienhe"
          type="text"
          value={values.lienHe}
          onInput={set("lienHe")}
          aria-invalid={errors.lienHe ? "true" : undefined}
        />
      </Field>
      <Field id="tdmu-ticket-lydo" label="Nội dung cần tư vấn (không bắt buộc)" error={errors.lyDo}>
        <textarea
          id="tdmu-ticket-lydo"
          rows={3}
          value={values.lyDo}
          onInput={set("lyDo")}
          aria-invalid={errors.lyDo ? "true" : undefined}
        />
      </Field>
      {serverError && (
        <p class="field-error" role="alert">
          {serverError}
        </p>
      )}
      <div class="ticket-actions">
        <button type="button" class="btn btn-secondary" onClick={props.onClose}>
          Hủy
        </button>
        <button type="submit" class="btn" disabled={submitting}>
          Gửi yêu cầu
        </button>
      </div>
    </form>
  );
}

function Field(props: { id: string; label: string; error?: string; children: JSX.Element }) {
  return (
    <div class="field">
      <label for={props.id}>{props.label}</label>
      {props.children}
      {props.error && <span class="field-error">{props.error}</span>}
    </div>
  );
}
