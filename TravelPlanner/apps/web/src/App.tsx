import { useState } from 'react';
import ChatPanel from './components/ChatPanel';
import MemoryPanel from './components/MemoryPanel';
import PlanPanel from './components/PlanPanel';
import TripsPanel from './components/TripsPanel';

type Tab = 'plan' | 'chat' | 'trips' | 'memory';

const TABS: { id: Tab; label: string }[] = [
  { id: 'plan', label: 'Plan a trip' },
  { id: 'chat', label: 'Chat' },
  { id: 'trips', label: 'My trips' },
  { id: 'memory', label: 'Memory' },
];

export default function App() {
  const [tab, setTab] = useState<Tab>('plan');

  return (
    <div className="app">
      <header className="header">
        <h1>AI Travel Planner</h1>
        <div className="tabs" role="tablist" aria-label="Mode">
          {TABS.map((t) => (
            <button
              key={t.id}
              id={`tab-${t.id}`}
              type="button"
              role="tab"
              aria-selected={tab === t.id}
              aria-controls={`panel-${t.id}`}
              className={tab === t.id ? 'tab active' : 'tab'}
              onClick={() => setTab(t.id)}
            >
              {t.label}
            </button>
          ))}
        </div>
      </header>

      {/* All panels stay mounted so switching tabs keeps their state. */}
      <section
        id="panel-plan"
        role="tabpanel"
        aria-labelledby="tab-plan"
        className="panel panel-scroll"
        hidden={tab !== 'plan'}
      >
        <PlanPanel />
      </section>
      <section id="panel-chat" role="tabpanel" aria-labelledby="tab-chat" className="panel" hidden={tab !== 'chat'}>
        <ChatPanel />
      </section>
      <section
        id="panel-trips"
        role="tabpanel"
        aria-labelledby="tab-trips"
        className="panel panel-scroll"
        hidden={tab !== 'trips'}
      >
        <TripsPanel active={tab === 'trips'} />
      </section>
      <section
        id="panel-memory"
        role="tabpanel"
        aria-labelledby="tab-memory"
        className="panel panel-scroll"
        hidden={tab !== 'memory'}
      >
        <MemoryPanel active={tab === 'memory'} />
      </section>
    </div>
  );
}
