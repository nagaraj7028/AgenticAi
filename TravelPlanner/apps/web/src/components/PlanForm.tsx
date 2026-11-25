import { useState, type FormEvent } from 'react';
import type { PlanRequest } from '../api/plan';

interface PlanFormProps {
  isLoading: boolean;
  onSubmit: (request: PlanRequest) => void;
}

export default function PlanForm({ isLoading, onSubmit }: PlanFormProps) {
  const [destination, setDestination] = useState('');
  const [days, setDays] = useState(3);
  const [travellers, setTravellers] = useState(2);
  const [budget, setBudget] = useState(20000);
  const [currency, setCurrency] = useState('INR');
  const [startDate, setStartDate] = useState('');
  const [interests, setInterests] = useState('');
  const [origin, setOrigin] = useState('');

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    onSubmit({
      destination: destination.trim(),
      days,
      travellers,
      budget,
      currency,
      startDate: startDate || undefined,
      origin: origin.trim() || undefined,
      interests: interests
        .split(',')
        .map((i) => i.trim())
        .filter(Boolean),
    });
  }

  return (
    <form className="plan-form" onSubmit={handleSubmit}>
      <label className="field field-wide">
        <span>Destination</span>
        <input
          value={destination}
          onChange={(e) => setDestination(e.target.value)}
          placeholder="e.g. Goa"
          required
          minLength={2}
          maxLength={100}
        />
      </label>

      <label className="field">
        <span>Days</span>
        <input type="number" min={1} max={14} value={days} onChange={(e) => setDays(e.target.valueAsNumber)} required />
      </label>

      <label className="field">
        <span>Travellers</span>
        <input
          type="number"
          min={1}
          max={20}
          value={travellers}
          onChange={(e) => setTravellers(e.target.valueAsNumber)}
          required
        />
      </label>

      <label className="field">
        <span>Total budget</span>
        <input type="number" min={1} value={budget} onChange={(e) => setBudget(e.target.valueAsNumber)} required />
      </label>

      <label className="field">
        <span>Currency</span>
        <select value={currency} onChange={(e) => setCurrency(e.target.value)}>
          <option value="INR">INR</option>
          <option value="USD">USD</option>
          <option value="EUR">EUR</option>
          <option value="GBP">GBP</option>
        </select>
      </label>

      <label className="field">
        <span>Start date (optional)</span>
        <input type="date" value={startDate} onChange={(e) => setStartDate(e.target.value)} />
      </label>

      <label className="field">
        <span>Travelling from (optional)</span>
        <input value={origin} onChange={(e) => setOrigin(e.target.value)} placeholder="e.g. Pune" maxLength={100} />
      </label>

      <label className="field field-wide">
        <span>Interests (comma separated)</span>
        <input
          value={interests}
          onChange={(e) => setInterests(e.target.value)}
          placeholder="beaches, food, history"
        />
      </label>

      <button type="submit" className="primary" disabled={isLoading}>
        {isLoading ? 'Planning…' : 'Plan my trip'}
      </button>
    </form>
  );
}
