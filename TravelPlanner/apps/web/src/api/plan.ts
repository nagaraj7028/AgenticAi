import { apiFetch, readProblem } from './http';

export interface PlanRequest {
  destination: string;
  days: number;
  travellers: number;
  budget: number;
  currency: string;
  startDate?: string;
  interests?: string[];
  origin?: string;
}

export interface Activity {
  time: string;
  name: string;
  description: string;
  category: string;
  estimatedCost: number;
}

export interface DayPlan {
  day: number;
  title: string;
  weather: string;
  activities: Activity[];
  dayTotal: number;
}

export interface ToolCallInfo {
  name: string;
  arguments: string;
}

export interface GuideSource {
  id: string;
  section: string;
  url: string;
}

export interface Itinerary {
  destination: string;
  summary: string;
  travellers: number;
  currency: string;
  budget: number;
  days: DayPlan[];
  tips: string[];
  totalEstimatedCost: number;
  isWithinBudget: boolean;
  toolCalls: ToolCallInfo[];
  sources: GuideSource[];
  personalizedWith: string[];
  agentSteps: AgentStep[];
  tripId?: string | null;
  usage?: PlanUsage | null;
  warnings?: string[] | null;
}

export interface PlanUsage {
  modelCalls: number;
  inputTokens: number;
  outputTokens: number;
  estimatedCostUsd: number;
}

export interface AgentStep {
  agent: string;
  summary: string;
  toolCalls: ToolCallInfo[];
  durationMs: number;
}

export type PlannerMode = 'Team' | 'Single';

export interface PlanProgress {
  agent: string;
  status: 'started' | 'done' | 'failed';
  summary?: string | null;
}

interface PlanStreamEvent {
  progress?: PlanProgress;
  itinerary?: Itinerary;
  error?: string;
}

// Server-sent events over POST (EventSource only supports GET): "progress" events, then one "result" or "error".
export async function streamPlan(
  request: PlanRequest,
  mode: PlannerMode,
  onProgress: (progress: PlanProgress) => void,
  signal?: AbortSignal,
): Promise<Itinerary> {
  const res = await apiFetch(`/api/plan/stream?mode=${mode}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(request),
    signal,
  });

  if (!res.ok || !res.body) throw await readProblem(res);

  const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
  let buffer = '';
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    buffer += value.replace(/\r\n/g, '\n');

    // Events are separated by a blank line.
    let end: number;
    while ((end = buffer.indexOf('\n\n')) >= 0) {
      const event = parseEvent(buffer.slice(0, end));
      buffer = buffer.slice(end + 2);
      if (event?.type === 'progress' && event.data.progress) onProgress(event.data.progress);
      else if (event?.type === 'result' && event.data.itinerary) return event.data.itinerary;
      else if (event?.type === 'error') throw new Error(event.data.error ?? 'Could not create an itinerary.');
    }
  }

  throw new Error('The connection closed before the plan was ready. Please try again.');
}

function parseEvent(block: string): { type: string; data: PlanStreamEvent } | null {
  let type = 'message';
  const data: string[] = [];
  for (const line of block.split('\n')) {
    if (line.startsWith('event:')) type = line.slice(6).trim();
    else if (line.startsWith('data:')) data.push(line.slice(5).trimStart());
  }
  return data.length > 0 ? { type, data: JSON.parse(data.join('\n')) as PlanStreamEvent } : null;
}
