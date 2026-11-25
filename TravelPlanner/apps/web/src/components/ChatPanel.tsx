import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import Markdown from 'react-markdown';
import {
  deleteThread,
  getThread,
  listThreads,
  streamChat,
  type ChatMessage,
  type ThreadSummary,
} from '../api/chat';

const THREAD_KEY = 'travelplanner.threadId';

export default function ChatPanel() {
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [threads, setThreads] = useState<ThreadSummary[]>([]);
  const [threadId, setThreadId] = useState<string | null>(() => localStorage.getItem(THREAD_KEY));
  const [input, setInput] = useState('');
  const [isStreaming, setIsStreaming] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const abortRef = useRef<AbortController | null>(null);
  const bottomRef = useRef<HTMLDivElement>(null);
  // Ignores a slow thread load if the user has already switched to another thread.
  const loadIdRef = useRef(0);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages]);

  const refreshThreads = useCallback(async () => {
    try {
      setThreads(await listThreads());
    } catch {
      // The list is a convenience; chatting still works without it.
    }
  }, []);

  const rememberThread = useCallback((id: string | null) => {
    setThreadId(id);
    if (id) localStorage.setItem(THREAD_KEY, id);
    else localStorage.removeItem(THREAD_KEY);
  }, []);

  const openThread = useCallback(
    async (id: string | null) => {
      const loadId = ++loadIdRef.current;
      rememberThread(id);
      setMessages([]);
      setError(null);
      if (!id) return;
      try {
        const thread = await getThread(id);
        if (loadId !== loadIdRef.current) return;
        if (thread) setMessages(thread.messages);
        else rememberThread(null);
      } catch (err) {
        if (loadId === loadIdRef.current) {
          setError(err instanceof Error ? err.message : 'Could not load the conversation');
        }
      }
    },
    [rememberThread],
  );

  // Restore the last conversation after a page reload.
  useEffect(() => {
    void refreshThreads();
    void openThread(localStorage.getItem(THREAD_KEY));
  }, [refreshThreads, openThread]);

  async function handleDelete() {
    if (!threadId || !window.confirm('Delete this conversation?')) return;
    try {
      await deleteThread(threadId);
      await openThread(null);
      await refreshThreads();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not delete the conversation');
    }
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    const text = input.trim();
    if (!text || isStreaming) return;

    setMessages((prev) => [...prev, { role: 'user', content: text }, { role: 'assistant', content: '' }]);
    setInput('');
    setError(null);
    setIsStreaming(true);

    const controller = new AbortController();
    abortRef.current = controller;

    try {
      await streamChat(
        threadId,
        text,
        rememberThread,
        (token) =>
          setMessages((prev) => {
            const last = prev[prev.length - 1];
            return [...prev.slice(0, -1), { ...last, content: last.content + token }];
          }),
        controller.signal,
      );
    } catch (err) {
      if (!controller.signal.aborted) {
        setError(err instanceof Error ? err.message : 'Something went wrong');
      }
    } finally {
      // Drop an empty assistant placeholder left by a failed request.
      setMessages((prev) => {
        const last = prev[prev.length - 1];
        return last?.role === 'assistant' && !last.content ? prev.slice(0, -1) : prev;
      });
      setIsStreaming(false);
      abortRef.current = null;
      void refreshThreads();
    }
  }

  return (
    <>
      <div className="chat-toolbar">
        <label htmlFor="thread" className="visually-hidden">
          Conversation
        </label>
        <select
          id="thread"
          value={threadId ?? ''}
          onChange={(e) => void openThread(e.target.value || null)}
          disabled={isStreaming}
        >
          <option value="">New conversation</option>
          {threads.map((t) => (
            <option key={t.id} value={t.id}>
              {t.title}
            </option>
          ))}
        </select>
        <button type="button" onClick={() => void openThread(null)} disabled={isStreaming || !threadId}>
          New chat
        </button>
        <button type="button" onClick={() => void handleDelete()} disabled={isStreaming || !threadId}>
          Delete
        </button>
      </div>

      <div className="messages" aria-live="polite">
        {messages.length === 0 && (
          <p className="empty">Try: "Plan a 3-day trip to Goa in December on a mid-range budget."</p>
        )}
        {messages.map((m, i) => (
          <div key={i} className={`message ${m.role}`}>
            {!m.content ? (
              isStreaming && i === messages.length - 1 ? '…' : ''
            ) : m.role === 'assistant' ? (
              // react-markdown never renders raw HTML from the model, and strips unsafe link protocols.
              <Markdown components={{ a: (props) => <a {...props} target="_blank" rel="noopener noreferrer" /> }}>
                {m.content}
              </Markdown>
            ) : (
              m.content
            )}
          </div>
        ))}
        {error && (
          <div className="error" role="alert">
            {error}
          </div>
        )}
        <div ref={bottomRef} />
      </div>

      <form className="composer" onSubmit={handleSubmit}>
        <label htmlFor="prompt" className="visually-hidden">
          Message
        </label>
        <input
          id="prompt"
          value={input}
          onChange={(e) => setInput(e.target.value)}
          placeholder="Where do you want to go?"
          autoComplete="off"
          disabled={isStreaming}
        />
        {isStreaming ? (
          <button type="button" onClick={() => abortRef.current?.abort()}>
            Stop
          </button>
        ) : (
          <button type="submit" disabled={!input.trim()}>
            Send
          </button>
        )}
      </form>
    </>
  );
}
