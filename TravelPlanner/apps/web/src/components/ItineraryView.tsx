import type { ReactNode } from 'react';
import type { GuideSource, Itinerary } from '../api/plan';

export default function ItineraryView({ itinerary }: { itinerary: Itinerary }) {
  const money = new Intl.NumberFormat(undefined, {
    style: 'currency',
    currency: itinerary.currency,
    maximumFractionDigits: 0,
  });
  const cite = (text: string) => withCitations(text, itinerary.sources);

  return (
    <article className="itinerary" aria-label={`Itinerary for ${itinerary.destination}`}>
      <header className="itinerary-header">
        <h2>{itinerary.destination}</h2>
        <p>{itinerary.summary}</p>
        <p className={`budget ${itinerary.isWithinBudget ? 'ok' : 'over'}`}>
          Estimated total: <strong>{money.format(itinerary.totalEstimatedCost)}</strong> of{' '}
          {money.format(itinerary.budget)} budget for {itinerary.travellers} traveller
          {itinerary.travellers > 1 ? 's' : ''}
          {itinerary.isWithinBudget ? '' : ' (over budget)'}
        </p>
        {itinerary.personalizedWith.length > 0 && (
          <p className="personalized">
            Personalised using what we remember: {itinerary.personalizedWith.join(' · ')}
          </p>
        )}
      </header>

      {itinerary.warnings && itinerary.warnings.length > 0 && (
        <section className="budget over" aria-label="Plan warnings">
          <h3>Plan warnings</h3>
          <ul>
            {itinerary.warnings.map((warning, i) => (
              <li key={i}>{warning}</li>
            ))}
          </ul>
        </section>
      )}

      {itinerary.days.map((day) => (
        <section key={day.day} className="day-card">
          <h3>
            Day {day.day}: {day.title}
          </h3>
          <p className="weather">{day.weather}</p>
          <ol className="activities">
            {day.activities.map((a, i) => (
              <li key={i} className="activity">
                <time className="activity-time">{a.time}</time>
                <div className="activity-body">
                  <div className="activity-name">
                    {a.name} <span className={`tag tag-${a.category}`}>{a.category}</span>
                  </div>
                  <p>{cite(a.description)}</p>
                </div>
                <span className="activity-cost">{a.estimatedCost > 0 ? money.format(a.estimatedCost) : 'Free'}</span>
              </li>
            ))}
          </ol>
          <p className="day-total">Day total: {money.format(day.dayTotal)}</p>
        </section>
      ))}

      {itinerary.tips.length > 0 && (
        <section className="tips">
          <h3>Tips</h3>
          <ul>
            {itinerary.tips.map((tip, i) => (
              <li key={i}>{cite(tip)}</li>
            ))}
          </ul>
        </section>
      )}

      {itinerary.sources.length > 0 && (
        <section className="sources">
          <h3>Sources</h3>
          <ol>
            {itinerary.sources.map((s) => (
              <li key={s.id} id={`source-${s.id}`}>
                <a href={s.url} target="_blank" rel="noopener noreferrer">
                  Wikivoyage: {itinerary.destination} – {s.section}
                </a>
              </li>
            ))}
          </ol>
          <p className="attribution">
            Travel guide content from{' '}
            <a href="https://en.wikivoyage.org/" target="_blank" rel="noopener noreferrer">
              Wikivoyage
            </a>
            , licensed under{' '}
            <a href="https://creativecommons.org/licenses/by-sa/4.0/" target="_blank" rel="noopener noreferrer">
              CC BY-SA 4.0
            </a>
            .
          </p>
        </section>
      )}

      {itinerary.toolCalls.some((call) => call.name === 'SearchHotels') && (
        <p className="attribution">
          Hotel names come from{' '}
          <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">
            © OpenStreetMap contributors
          </a>{' '}
          (ODbL) when available, otherwise from demo data. Hotel prices are estimates, not live rates or availability.
        </p>
      )}

      <details className="tool-trace">
        <summary>How this plan was made ({describeTrace(itinerary)})</summary>
        {itinerary.agentSteps?.length > 0 ? (
          <ol className="agent-steps">
            {itinerary.agentSteps.map((step, i) => (
              <li key={i}>
                <strong>{step.agent}</strong> <span className="step-time">({(step.durationMs / 1000).toFixed(1)}s)</span>:{' '}
                {step.summary}
                {step.toolCalls.length > 0 && (
                  <ul>
                    {step.toolCalls.map((call, j) => (
                      <li key={j}>
                        <code>{call.name}</code> {formatArguments(call.arguments)}
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            ))}
          </ol>
        ) : itinerary.toolCalls.length === 0 ? (
          <p>The AI answered from its own knowledge without calling any tools.</p>
        ) : (
          <ol>
            {itinerary.toolCalls.map((call, i) => (
              <li key={i}>
                <code>{call.name}</code> {formatArguments(call.arguments)}
              </li>
            ))}
          </ol>
        )}
      </details>
    </article>
  );
}

function describeTrace(itinerary: Itinerary): string {
  const parts = [`${itinerary.toolCalls.length} tool calls`];
  if (itinerary.agentSteps?.length > 0) parts.unshift(`${itinerary.agentSteps.length} agent steps`);
  const usage = itinerary.usage;
  if (usage) {
    const tokens = usage.inputTokens + usage.outputTokens;
    parts.push(`${usage.modelCalls} model calls`, `${(tokens / 1000).toFixed(1)}k tokens`);
    if (usage.estimatedCostUsd > 0) parts.push(`~$${usage.estimatedCostUsd.toFixed(4)}`);
  }
  return parts.join(', ');
}

function formatArguments(json: string): string {
  try {
    const args = JSON.parse(json) as Record<string, unknown>;
    return Object.entries(args)
      .map(([key, value]) => `${key}: ${String(value)}`)
      .join(', ');
  } catch {
    return json;
  }
}

// Replaces verified "[jaipur-3fa2c1d9e0]" markers with numbered links to the Sources list.
function withCitations(text: string, sources: GuideSource[]): ReactNode[] {
  return text.split(/\s*\[([^\]]+)\]/g).map((part, i) => {
    if (i % 2 === 0) return part;
    const index = sources.findIndex((s) => s.id === part);
    return index < 0 ? null : (
      <sup key={i} className="citation">
        <a href={`#source-${part}`} aria-label={`Source ${index + 1}`}>
          [{index + 1}]
        </a>
      </sup>
    );
  });
}
