import { apiFetch, readProblem } from './http';
import type { Itinerary } from './plan';

export interface TripSummary {
  id: string;
  destination: string;
  days: number;
  startDate: string | null;
  totalEstimatedCost: number;
  currency: string;
  createdAt: string;
}

export async function listTrips(): Promise<TripSummary[]> {
  const res = await apiFetch('/api/trips');
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as TripSummary[];
}

export async function getTrip(id: string): Promise<Itinerary | null> {
  const res = await apiFetch(`/api/trips/${encodeURIComponent(id)}`);
  if (res.status === 404) return null;
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as Itinerary;
}

export async function deleteTrip(id: string): Promise<void> {
  const res = await apiFetch(`/api/trips/${encodeURIComponent(id)}`, { method: 'DELETE' });
  if (!res.ok && res.status !== 404) throw await readProblem(res);
}
