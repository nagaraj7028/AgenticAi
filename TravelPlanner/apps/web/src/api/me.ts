import { apiFetch, readProblem } from './http';

export interface DeletedUserData {
  conversations: number;
  messages: number;
  memories: number;
  trips: number;
}

export async function deleteMyData(): Promise<DeletedUserData> {
  const res = await apiFetch('/api/me/data', { method: 'DELETE' });
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as DeletedUserData;
}
