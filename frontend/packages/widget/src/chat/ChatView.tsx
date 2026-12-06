// Placeholder — Task 9 thay bằng giao diện chat thật.
export function ChatView(props: {
  apiBase: string;
  conversationId: string | null;
  onConversationId(id: string): void;
}) {
  return <div data-testid="chat-tab" class="tab-body" data-conversation-id={props.conversationId ?? ""} />;
}
