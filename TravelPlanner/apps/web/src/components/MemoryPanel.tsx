import { useCallback, useEffect, useState } from 'react';
import { deleteMyData } from '../api/me';
import { deleteAllMemories, deleteMemory, listMemories, type Memory } from '../api/memories';

const CATEGORY_LABELS: Record<string, string> = {
  preference: 'Preferences',
  profile: 'About you',
  need: 'Needs',
};

// Reloads whenever the tab is shown, because chats add memories in the background.
export default function MemoryPanel({ active }: { active: boolean }) {
  const [memories, setMemories] = useState<Memory[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setMemories(await listMemories());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not load memories');
    }
  }, []);

  useEffect(() => {
    if (active) void load();
  }, [active, load]);

  async function run(action: () => Promise<void>) {
    try {
      await action();
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Something went wrong');
    }
  }

  async function deleteEverything() {
    if (!window.confirm('Delete ALL your conversations, memories and saved trips? This cannot be undone.')) return;
    try {
      const deleted = await deleteMyData();
      localStorage.removeItem('travelplanner.threadId');
      window.alert(
        `Deleted ${deleted.conversations} conversations, ${deleted.memories} memories and ${deleted.trips} trips.`,
      );
      // Reload so every tab drops what it was showing.
      window.location.reload();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not delete your data');
    }
  }

  const groups = Object.entries(CATEGORY_LABELS)
    .map(([category, label]) => ({ label, items: (memories ?? []).filter((m) => m.category === category) }))
    .filter((g) => g.items.length > 0);

  return (
    <div className="list-panel">
      <p className="hint">
        Facts you share in chat are remembered and used to personalise future chats and plans. Deleting a chat does not
        delete what was learned from it; remove memories here.
      </p>
      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}
      {memories?.length === 0 && <p className="empty">Nothing remembered yet. Try telling the chat about your travel style.</p>}

      {groups.map((group) => (
        <section key={group.label}>
          <h2 className="list-heading">{group.label}</h2>
          <ul className="item-list">
            {group.items.map((m) => (
              <li key={m.id} className="item">
                <span>{m.text}</span>
                <button
                  type="button"
                  className="link-button"
                  aria-label={`Forget: ${m.text}`}
                  onClick={() => void run(() => deleteMemory(m.id))}
                >
                  Forget
                </button>
              </li>
            ))}
          </ul>
        </section>
      ))}

      {memories && memories.length > 0 && (
        <button
          type="button"
          className="danger"
          onClick={() => window.confirm('Forget everything remembered about you?') && void run(deleteAllMemories)}
        >
          Forget everything
        </button>
      )}

      <section className="privacy">
        <h2 className="list-heading">Your data</h2>
        <p className="hint">
          Conversations are deleted automatically after 90 days without activity. Email addresses, phone, card and ID
          numbers are removed from messages before they are stored or sent to the AI.
        </p>
        <button type="button" className="danger" onClick={() => void deleteEverything()}>
          Delete all my data
        </button>
      </section>
    </div>
  );
}
