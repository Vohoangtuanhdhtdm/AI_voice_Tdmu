import { afterEach, describe, expect, it, vi } from "vitest";
import { getConversationId, hasVoiceConsent, setConversationId, setVoiceConsent } from "./storage";

afterEach(() => {
  vi.restoreAllMocks();
  sessionStorage.clear();
  localStorage.clear();
});

describe("storage", () => {
  it("Round_trips_conversation_id_and_consent", () => {
    expect(getConversationId()).toBeNull();
    setConversationId("abc");
    expect(getConversationId()).toBe("abc");
    expect(sessionStorage.getItem("tdmu-advisor:conversation")).toBe("abc");

    expect(hasVoiceConsent()).toBe(false);
    setVoiceConsent();
    expect(hasVoiceConsent()).toBe(true);
    expect(localStorage.getItem("tdmu-advisor:voice-consent")).not.toBeNull();
  });

  it("Storage_failures_are_swallowed", () => {
    const boom = () => {
      throw new DOMException("blocked", "SecurityError");
    };
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(boom);
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(boom);

    expect(getConversationId()).toBeNull();
    expect(() => setConversationId("abc")).not.toThrow();
    expect(hasVoiceConsent()).toBe(false);
    expect(() => setVoiceConsent()).not.toThrow();
  });

  it("Missing_storage_objects_are_tolerated", () => {
    vi.spyOn(window, "sessionStorage", "get").mockImplementation(() => {
      throw new DOMException("blocked", "SecurityError");
    });
    expect(getConversationId()).toBeNull();
    expect(() => setConversationId("x")).not.toThrow();
  });
});
