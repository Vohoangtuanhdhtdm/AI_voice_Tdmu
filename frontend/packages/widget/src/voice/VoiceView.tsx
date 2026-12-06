// Placeholder — Task 12 thay bằng giao diện nói thật.
export function VoiceView(props: {
  apiBase: string;
  conversationId: string | null;
  onConversationId(id: string): void;
  deps?: unknown;
}) {
  return <div data-testid="voice-tab" class="tab-body" data-conversation-id={props.conversationId ?? ""} />;
}
