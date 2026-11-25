import { useCallback, useEffect, useState } from 'react';
import type { Itinerary } from '../api/plan';
import { deleteTrip, getTrip, listTrips, type TripSummary } from '../api/trips';
import ItineraryView from './ItineraryView';

// Every generated plan is saved; reloads when the tab is shown so new plans appear.
export default function TripsPanel({ active }: { active: boolean }) {
  const [trips, setTrips] = useState<TripSummary[] | null>(null);
  const [selected, setSelected] = useState<Itinerary | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setTrips(await listTrips());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not load trips');
    }
  }, []);

  useEffect(() => {
    if (active) void load();
  }, [active, load]);

  async function open(id: string) {
    try {
      setSelected(await getTrip(id));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not load the trip');
    }
  }

  async function remove(trip: TripSummary) {
    if (!window.confirm(`Delete the ${trip.destination} trip?`)) return;
    try {
      await deleteTrip(trip.id);
      if (selected?.tripId === trip.id) setSelected(null);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not delete the trip');
    }
  }

  if (selected) {
    return (
      <div className="list-panel">
        <button type="button" className="link-button" onClick={() => setSelected(null)}>
          ← All trips
        </button>
        <ItineraryView itinerary={selected} />
      </div>
    );
  }

  return (
    <div className="list-panel">
      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}
      {trips?.length === 0 && <p className="empty">No trips yet. Plans you create are saved here.</p>}
      <ul className="item-list">
        {trips?.map((t) => (
          <li key={t.id} className="item">
            <button type="button" className="link-button item-main" onClick={() => void open(t.id)}>
              <strong>{t.destination}</strong> · {t.days} day{t.days === 1 ? '' : 's'}
              {t.startDate ? ` from ${t.startDate}` : ''} ·{' '}
              {new Intl.NumberFormat(undefined, { style: 'currency', currency: t.currency, maximumFractionDigits: 0 }).format(
                t.totalEstimatedCost,
              )}
            </button>
            <button
              type="button"
              className="link-button"
              aria-label={`Delete ${t.destination} trip`}
              onClick={() => void remove(t)}
            >
              Delete
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}
