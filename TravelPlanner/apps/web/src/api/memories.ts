import { apiFetch, readProblem } from './http';

export type MemoryCategory = 'preference' | 'profile' | 'need';

export interface Memory {
  id: string;
  text: string;
  category: MemoryCategory;
  updatedAt: string;
}

export async function listMemories(): Promise<Memory[]> {
  const res = await apiFetch('/api/memories');
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as Memory[];
}

export async function deleteMemory(id: string): Promise<void> {
  const res = await apiFetch(`/api/memories/${encodeURIComponent(id)}`, { method: 'DELETE' });
  if (!res.ok && res.status !== 404) throw await readProblem(res);
}

export async function deleteAllMemories(): Promise<void> {
  const res = await apiFetch('/api/memories', { method: 'DELETE' });
  if (!res.ok) throw await readProblem(res);
}
