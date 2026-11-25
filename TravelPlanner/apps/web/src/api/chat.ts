import { apiFetch, readProblem } from './http';

export type ChatRole = 'user' | 'assistant';

export interface ChatMessage {
  role: ChatRole;
  content: string;
}

export interface ThreadSummary {
  id: string;
  title: string;
  updatedAt: string;
}

export interface Thread {
  id: string;
  title: string;
  messages: ChatMessage[];
}

// The server stores the history, so only the new message is sent. onThread receives the
// thread id (new or existing) as soon as the reply starts.
export async function streamChat(
  threadId: string | null,
  message: string,
  onThread: (threadId: string) => void,
  onToken: (token: string) => void,
  signal?: AbortSignal,
): Promise<void> {
  const res = await apiFetch('/api/chat', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ threadId, message }),
    signal,
  });

  if (!res.ok || !res.body) throw await readProblem(res);

  const id = res.headers.get('X-Thread-Id');
  if (id) onThread(id);

  const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    onToken(value);
  }
}

export async function listThreads(): Promise<ThreadSummary[]> {
  const res = await apiFetch('/api/threads');
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as ThreadSummary[];
}

// null when the thread no longer exists (deleted, or created by another browser).
export async function getThread(id: string): Promise<Thread | null> {
  const res = await apiFetch(`/api/threads/${encodeURIComponent(id)}`);
  if (res.status === 404) return null;
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as Thread;
}

export async function deleteThread(id: string): Promise<void> {
  const res = await apiFetch(`/api/threads/${encodeURIComponent(id)}`, { method: 'DELETE' });
  if (!res.ok && res.status !== 404) throw await readProblem(res);
}
