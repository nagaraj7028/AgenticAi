import { useRef, useState } from 'react';
import { streamPlan, type Itinerary, type PlannerMode, type PlanProgress, type PlanRequest } from '../api/plan';
import ItineraryView from './ItineraryView';
import PlanForm from './PlanForm';

export default function PlanPanel() {
  const [itinerary, setItinerary] = useState<Itinerary | null>(null);
  const [mode, setMode] = useState<PlannerMode>('Team');
  const [progress, setProgress] = useState<PlanProgress[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const abortRef = useRef<AbortController | null>(null);

  async function handleSubmit(request: PlanRequest) {
    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;

    setIsLoading(true);
    setError(null);
    setProgress([]);

    try {
      setItinerary(
        await streamPlan(request, mode, (p) => setProgress((prev) => [...prev, p]), controller.signal),
      );
    } catch (err) {
      if (!controller.signal.aborted) {
        setError(err instanceof Error ? err.message : 'Something went wrong');
      }
    } finally {
      if (abortRef.current === controller) {
        setIsLoading(false);
        abortRef.current = null;
      }
    }
  }

  return (
    <div className="plan-panel">
      <fieldset className="mode-switch" disabled={isLoading}>
        <legend>Planner</legend>
        <label>
          <input type="radio" name="mode" checked={mode === 'Team'} onChange={() => setMode('Team')} /> Team of agents
        </label>
        <label>
          <input type="radio" name="mode" checked={mode === 'Single'} onChange={() => setMode('Single')} /> Single agent
        </label>
      </fieldset>
      <PlanForm isLoading={isLoading} onSubmit={handleSubmit} />

      <div aria-live="polite">
        {isLoading && (
          <div className="progress">
            <ol className="progress-list">
              {latestPerAgent(progress).map((p) => (
                <li key={p.agent} className={`progress-item ${p.status}`}>
                  <strong>{p.agent}</strong>{' '}
                  <span className="progress-status">
                    {p.status === 'started' ? `${p.summary ?? 'working'}…` : p.status}
                  </span>
                  {p.status !== 'started' && p.summary && <span> – {p.summary}</span>}
                </li>
              ))}
              {progress.length === 0 && <li className="progress-item started">Starting…</li>}
            </ol>
            <button type="button" className="danger" onClick={() => abortRef.current?.abort()}>
              Stop
            </button>
          </div>
        )}
        {error && (
          <div className="error" role="alert">
            {error}
          </div>
        )}
        {!isLoading && itinerary && <ItineraryView itinerary={itinerary} />}
      </div>
    </div>
  );
}

// One row per agent, in the order they first reported, showing their latest status.
function latestPerAgent(reports: PlanProgress[]): PlanProgress[] {
  const latest = new Map<string, PlanProgress>();
  for (const report of reports) latest.set(report.agent, report);
  return [...latest.values()];
}
