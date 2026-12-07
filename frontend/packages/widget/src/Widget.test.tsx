import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/preact";

// Tab Chat/Nói thay bằng bản giả để kiểm tra Widget chia sẻ conversationId qua props,
// độc lập với nội dung thật của từng tab (Task 9, Task 12).
vi.mock("./chat/ChatView", () => ({
  ChatView: (props: { conversationId: string | null; onConversationId(id: string): void }) => (
    <div data-testid="chat-tab">
      <span data-testid="chat-conv">{props.conversationId ?? ""}</span>
      <button onClick={() => props.onConversationId("conv-123")}>set-id</button>
    </div>
  ),
}));
vi.mock("./voice/VoiceView", () => ({
  VoiceView: (props: { conversationId: string | null }) => (
    <div data-testid="voice-tab">
      <span data-testid="voice-conv">{props.conversationId ?? ""}</span>
    </div>
  ),
}));

import { Widget } from "./Widget";
import { autoMount, mount } from "./main";

function shadow(host: Element) {
  return within(host.shadowRoot as unknown as HTMLElement);
}

afterEach(() => {
  document.querySelectorAll("#tdmu-advisor-root").forEach((n) => n.remove());
  document.querySelectorAll("script[data-test]").forEach((n) => n.remove());
  sessionStorage.clear();
  vi.restoreAllMocks();
});

describe("mount", () => {
  it("Mount_renders_launcher_inside_shadow_root", () => {
    mount("http://api.test");
    const host = document.getElementById("tdmu-advisor-root")!;
    expect(host).not.toBeNull();
    expect(host.shadowRoot).not.toBeNull();
    expect(host.shadowRoot!.querySelector("style")!.textContent).toContain(":host");
    const launcher = shadow(host).getByRole("button", { name: "Mở trợ lý tuyển sinh" });
    expect(launcher).toBeInTheDocument();
    // Không lọt ra light DOM của trang.
    expect(screen.queryByRole("button", { name: "Mở trợ lý tuyển sinh" })).toBeNull();
  });

  it("Mount_twice_keeps_single_widget", () => {
    mount("http://api.test");
    mount("http://api.test");
    expect(document.querySelectorAll("#tdmu-advisor-root")).toHaveLength(1);
    const host = document.getElementById("tdmu-advisor-root")!;
    expect(shadow(host).getAllByRole("button", { name: "Mở trợ lý tuyển sinh" })).toHaveLength(1);
  });

  it("Mount_into_custom_host", () => {
    const container = document.createElement("section");
    document.body.appendChild(container);
    mount("http://api.test", container);
    expect(container.querySelector("#tdmu-advisor-root")).not.toBeNull();
    container.remove();
  });

  it("Auto_mount_reads_data_api_and_strips_trailing_slash", () => {
    const script = document.createElement("script");
    script.setAttribute("src", "https://cdn.test/advisor-widget.js");
    script.dataset.api = "http://api.test/";
    script.dataset.test = "1";
    document.head.appendChild(script);
    autoMount();
    const host = document.getElementById("tdmu-advisor-root");
    expect(host).not.toBeNull();
    expect(host!.dataset.api).toBe("http://api.test");
  });

  it("Auto_mount_without_data_api_logs_and_does_not_render", () => {
    const err = vi.spyOn(console, "error").mockImplementation(() => {});
    autoMount();
    expect(err).toHaveBeenCalledWith("advisor-widget: thiếu data-api");
    expect(document.getElementById("tdmu-advisor-root")).toBeNull();
  });
});

describe("Widget", () => {
  it("Open_switch_tabs_and_close", () => {
    render(<Widget apiBase="http://api.test" />);
    expect(screen.queryByRole("dialog")).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByText("Trợ lý tuyển sinh TDMU")).toBeInTheDocument();
    expect(
      within(dialog).getByText("Trợ lý AI có thể sai sót. Thông tin chính thức xem tại website của Trường."),
    ).toBeInTheDocument();

    const chatTab = screen.getByRole("tab", { name: "Chat" });
    const voiceTab = screen.getByRole("tab", { name: "Nói" });
    expect(chatTab).toHaveAttribute("aria-selected", "true");
    expect(voiceTab).toHaveAttribute("aria-selected", "false");
    expect(screen.getByTestId("chat-tab")).toBeInTheDocument();
    expect(screen.queryByTestId("voice-tab")).toBeNull();

    fireEvent.click(voiceTab);
    expect(voiceTab).toHaveAttribute("aria-selected", "true");
    expect(screen.getByTestId("voice-tab")).toBeInTheDocument();
    expect(screen.queryByTestId("chat-tab")).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Đóng" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" })).toBeInTheDocument();
  });

  it("Conversation_id_shared_between_tabs", () => {
    render(<Widget apiBase="http://api.test" />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    fireEvent.click(screen.getByRole("button", { name: "set-id" }));
    expect(screen.getByTestId("chat-conv")).toHaveTextContent("conv-123");

    fireEvent.click(screen.getByRole("tab", { name: "Nói" }));
    expect(screen.getByTestId("voice-conv")).toHaveTextContent("conv-123");
    expect(sessionStorage.getItem("tdmu-advisor:conversation")).toBe("conv-123");
  });

  it("Conversation_id_restored_from_session_storage", () => {
    sessionStorage.setItem("tdmu-advisor:conversation", "conv-old");
    render(<Widget apiBase="http://api.test" />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    expect(screen.getByTestId("chat-conv")).toHaveTextContent("conv-old");
  });
});
