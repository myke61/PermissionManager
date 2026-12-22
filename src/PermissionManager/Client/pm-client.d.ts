// Type definitions for pm-client.js (PermissionManager frontend client)

export interface PmUser {
  id: number;
  userName: string;
  isSuperAdmin: boolean;
  roles: string[];
  permissions: string[];
}

export interface PmState {
  isAuthenticated: boolean;
  user: PmUser | null;
}

export type PmChangeReason = "login" | "logout" | "refresh" | "user" | "expired";

export interface PmSession {
  id: string;
  createdAt: string;
  lastSeenAt: string;
  expiresAt: string;
  ipAddress: string | null;
  /** e.g. "Chrome · macOS" */
  deviceName: string | null;
  userAgent: string | null;
  /** This device. */
  isCurrent: boolean;
}

export interface PmStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

export interface PmClientOptions {
  /** PermissionManager API base, e.g. "https://api.example.com/api/pm". Default: the script's origin + "/api/pm", else "/api/pm". */
  baseUrl?: string;
  /** Base for relative paths given to api(), e.g. "https://api.example.com". Default: same origin. */
  apiUrl?: string;
  /** Where the session is kept. Default "local" (localStorage). */
  storage?: "local" | "session" | "memory" | PmStorage;
  /** Storage key. Default "pm_session". */
  storageKey?: string;
  /** Refresh the access token this many seconds before it expires. Default 30. */
  refreshBeforeSeconds?: number;
  /** Called when the session can't be refreshed any more (user must sign in again). */
  onSessionExpired?: () => void;
  /** Custom fetch (tests, SSR). */
  fetch?: typeof fetch;
}

export interface PmError extends Error {
  name: "PmError";
  status: number;
  /** Stable error code from the server: invalid_credentials, account_locked, forbidden, rate_limited, session_expired ... */
  code: string | null;
  details: string[] | null;
  /** Missing permission key on 403 forbidden. */
  permission: string | null;
  /** Seconds to wait on 429 rate_limited. */
  retryAfterSeconds: number | null;
  data: unknown;
}

export interface PmClient {
  /** Signs in with user name or email (works for every login mode) and loads permissions. */
  /** Signs in with user name or email (works for every login mode) and loads permissions. */
  login(identifier: string, password: string): Promise<PmUser | null>;
  login(credentials: { userName?: string; email?: string; password: string }): Promise<PmUser | null>;
  /** The signed-in user's active sessions (devices). */
  sessions: {
    list(): Promise<PmSession[]>;
    revoke(id: string): Promise<void>;
    /** Resolves with the number of sessions closed. */
    revokeOthers(): Promise<number>;
  };
  /** Signs out and revokes the refresh token on the server. */
  logout(): Promise<void>;
  /** Call once at startup: restores the stored session and loads permissions. */
  init(): Promise<PmUser | null>;
  /** Reloads roles/permissions from the server (e.g. after an admin changed them). */
  loadUser(): Promise<PmUser | null>;
  refresh(): Promise<string>;
  /** A valid access token (refreshed if about to expire) or null when signed out. */
  getAccessToken(): Promise<string | null>;
  /** fetch() with the Bearer token; refreshes and retries once on 401. */
  fetch(input: RequestInfo | URL, init?: RequestInit): Promise<Response>;
  /** JSON helper for your API. Throws PmError when the response is not OK. */
  api<T = any>(method: string, path: string, body?: unknown): Promise<T>;
  changePassword(currentPassword: string, newPassword: string): Promise<unknown>;
  forgotPassword(identifier: string, language?: string): Promise<void>;
  resetPassword(token: string, newPassword: string): Promise<void>;

  /** true when the user has the permission (SuperAdmin: always). */
  can(permission: string): boolean;
  /** true when the user has at least one of them. */
  canAny(...permissions: Array<string | string[]>): boolean;
  /** true when the user has all of them. */
  canAll(...permissions: Array<string | string[]>): boolean;
  hasRole(role: string): boolean;

  /** Shows/hides elements with data-pm-permission, data-pm-permission-all, data-pm-role, data-pm-authenticated, data-pm-anonymous. */
  applyPermissions(root?: ParentNode | Element): void;
  /** applyPermissions and keep it up to date (login/logout, elements added later). Returns a stop function. */
  bindDom(root?: ParentNode | Element): () => void;

  /** Listen to login, logout, refresh, user loaded and session expiry. Returns unsubscribe. */
  subscribe(listener: (state: PmState, reason: PmChangeReason) => void): () => void;
  onChange(listener: (state: PmState, reason: PmChangeReason) => void): () => void;
  /** Stable snapshot (same object until something changes) — for React useSyncExternalStore. */
  getState(): PmState;

  readonly user: PmUser | null;
  readonly isAuthenticated: boolean;
  readonly isSuperAdmin: boolean;
  readonly permissions: string[];
  readonly baseUrl: string;
}

export function create(options?: PmClientOptions): PmClient;
export const version: string;

declare const PermissionManagerClient: { create: typeof create; version: string };
export default PermissionManagerClient;

declare global {
  interface Window {
    PermissionManagerClient: { create: typeof create; version: string };
  }
}
