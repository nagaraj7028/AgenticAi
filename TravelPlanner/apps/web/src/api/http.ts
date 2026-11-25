const USER_ID_KEY = 'travelplanner.userId';

// Anonymous per-browser id until real sign-in: the server keeps each user's data separate by it.
export function getUserId(): string {
  let id = localStorage.getItem(USER_ID_KEY);
  if (!id) {
    id = crypto.randomUUID();
    localStorage.setItem(USER_ID_KEY, id);
  }
  return id;
}

export function apiFetch(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  headers.set('X-User-Id', getUserId());
  return fetch(path, { ...init, headers });
}

export async function readProblem(res: Response): Promise<Error> {
  // ASP.NET Core returns RFC 7807 ProblemDetails for errors.
  const problem = (await res.json().catch(() => null)) as {
    title?: string;
    detail?: string;
    errors?: Record<string, string[]>;
  } | null;

  const fieldErrors = problem?.errors ? Object.values(problem.errors).flat().join(' ') : '';
  return new Error(fieldErrors || problem?.detail || problem?.title || `Request failed (${res.status})`);
}
