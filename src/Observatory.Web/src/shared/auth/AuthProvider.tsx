import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { ApiBusinessError, envelopeRequest, requireData } from "../api/client";
import type { AuthSession, SessionUser, Tenant } from "../types";

const ACCESS_KEY = "observatory.access";
const REFRESH_KEY = "observatory.refresh";
const TENANT_KEY = "observatory.tenant";
const LEGACY_ACCESS_KEY = "observe.access";
const LEGACY_REFRESH_KEY = "observe.refresh";
const LEGACY_TENANT_KEY = "observe.tenant";

function readMigratedValue(storage: Storage, key: string, legacyKey: string) {
  const current = storage.getItem(key);
  if (current) {
    return current;
  }
  const legacy = storage.getItem(legacyKey);
  if (legacy) {
    storage.setItem(key, legacy);
    storage.removeItem(legacyKey);
  }
  return legacy;
}

function readTenantId(storage: Storage) {
  const value = readMigratedValue(storage, TENANT_KEY, LEGACY_TENANT_KEY);
  if (!value) {
    return null;
  }
  const parsed = Number.parseInt(value, 10);
  return Number.isFinite(parsed) ? parsed : null;
}

type AuthContextValue = {
  user: SessionUser | null;
  tenants: Tenant[];
  activeTenantId: number | null;
  activeTenant: Tenant | null;
  loading: boolean;
  setActiveTenantId: (tenantId: number) => void;
  login: (userName: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  refreshIdentity: () => Promise<void>;
  request: <T>(path: string, init?: RequestInit) => Promise<T>;
};

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<SessionUser | null>(null);
  const [tenants, setTenants] = useState<Tenant[]>([]);
  const [activeTenantId, setActiveTenantIdState] = useState<number | null>(() =>
    readTenantId(localStorage),
  );
  const [loading, setLoading] = useState(true);
  const accessRef = useRef<string | null>(
    readMigratedValue(sessionStorage, ACCESS_KEY, LEGACY_ACCESS_KEY),
  );
  const refreshRef = useRef<string | null>(
    readMigratedValue(sessionStorage, REFRESH_KEY, LEGACY_REFRESH_KEY),
  );
  const refreshPromiseRef = useRef<Promise<string> | null>(null);

  const applySession = useCallback((session: AuthSession) => {
    accessRef.current = session.accessToken;
    refreshRef.current = session.refreshToken;
    sessionStorage.setItem(ACCESS_KEY, session.accessToken);
    sessionStorage.setItem(REFRESH_KEY, session.refreshToken);
    sessionStorage.removeItem(LEGACY_ACCESS_KEY);
    sessionStorage.removeItem(LEGACY_REFRESH_KEY);
  }, []);

  const clearSession = useCallback(() => {
    accessRef.current = null;
    refreshRef.current = null;
    sessionStorage.removeItem(ACCESS_KEY);
    sessionStorage.removeItem(REFRESH_KEY);
    sessionStorage.removeItem(LEGACY_ACCESS_KEY);
    sessionStorage.removeItem(LEGACY_REFRESH_KEY);
    setUser(null);
    setTenants([]);
  }, []);

  const refreshAccessToken = useCallback(async () => {
    if (refreshPromiseRef.current) {
      return refreshPromiseRef.current;
    }

    const refreshToken = refreshRef.current;
    if (!refreshToken) {
      throw new ApiBusinessError("AUTH_401", "会话已失效。");
    }

    refreshPromiseRef.current = (async () => {
      const body = await envelopeRequest<AuthSession>("/api/v1/auth/refresh", {
        method: "POST",
        body: JSON.stringify({ refreshToken }),
      });
      if (body.code !== "OK" || !body.data) {
        clearSession();
        throw new ApiBusinessError(body.code, body.msg);
      }
      applySession(body.data);
      return body.data.accessToken;
    })().finally(() => {
      refreshPromiseRef.current = null;
    });

    return refreshPromiseRef.current;
  }, [applySession, clearSession]);

  const loadIdentity = useCallback(async (accessToken: string) => {
    const [meBody, tenantBody] = await Promise.all([
      envelopeRequest<SessionUser>("/api/v1/auth/me", {}, accessToken),
      envelopeRequest<Tenant[]>("/api/v1/tenants", {}, accessToken),
    ]);
    if (meBody.code !== "OK" || tenantBody.code !== "OK") {
      throw new ApiBusinessError(
        meBody.code !== "OK" ? meBody.code : tenantBody.code,
        meBody.code !== "OK" ? meBody.msg : tenantBody.msg,
      );
    }

    const nextTenants = tenantBody.data ?? [];
    setUser(meBody.data);
    setTenants(nextTenants);
    const current = readTenantId(localStorage);
    const nextActive =
      nextTenants.find((tenant) => tenant.id === current)?.id ?? nextTenants[0]?.id ?? null;
    setActiveTenantIdState(nextActive);
    if (nextActive) {
      localStorage.setItem(TENANT_KEY, String(nextActive));
    }
  }, []);

  const request = useCallback(
    async <T,>(path: string, init: RequestInit = {}): Promise<T> => {
      let accessToken = accessRef.current;
      let body = await envelopeRequest<T>(path, init, accessToken);
      if (body.code === "AUTH_401") {
        accessToken = await refreshAccessToken();
        body = await envelopeRequest<T>(path, init, accessToken);
      }
      return requireData(body);
    },
    [refreshAccessToken],
  );

  const login = useCallback(
    async (userName: string, password: string) => {
      const body = await envelopeRequest<AuthSession>("/api/v1/auth/login", {
        method: "POST",
        body: JSON.stringify({ userName, password }),
      });
      if (body.code !== "OK" || !body.data) {
        throw new ApiBusinessError(body.code, body.msg);
      }

      applySession(body.data);
      await loadIdentity(body.data.accessToken);
    },
    [applySession, loadIdentity],
  );

  const logout = useCallback(async () => {
    const refreshToken = refreshRef.current;
    if (refreshToken) {
      try {
        await envelopeRequest("/api/v1/auth/logout", {
          method: "POST",
          body: JSON.stringify({ refreshToken }),
        });
      } catch {
        // Local state is cleared even when the network call fails.
      }
    }
    clearSession();
    localStorage.removeItem(TENANT_KEY);
    localStorage.removeItem(LEGACY_TENANT_KEY);
    setActiveTenantIdState(null);
  }, [clearSession]);

  useEffect(() => {
    let cancelled = false;
    const bootstrap = async () => {
      try {
        const accessToken = refreshRef.current ? await refreshAccessToken() : accessRef.current;
        if (!accessToken) {
          return;
        }
        if (!cancelled) {
          await loadIdentity(accessToken);
        }
      } catch {
        if (!cancelled) {
          clearSession();
        }
      } finally {
        if (!cancelled) {
          setLoading(false);
        }
      }
    };

    void bootstrap();
    return () => {
      cancelled = true;
    };
  }, [clearSession, loadIdentity, refreshAccessToken]);

  const setActiveTenantId = useCallback((tenantId: number) => {
    setActiveTenantIdState(tenantId);
    localStorage.setItem(TENANT_KEY, String(tenantId));
  }, []);

  const refreshIdentity = useCallback(async () => {
    const accessToken = accessRef.current;
    if (accessToken) {
      await loadIdentity(accessToken);
    }
  }, [loadIdentity]);

  const value = useMemo<AuthContextValue>(
    () => ({
      user,
      tenants,
      activeTenantId,
      activeTenant: tenants.find((tenant) => tenant.id === activeTenantId) ?? null,
      loading,
      setActiveTenantId,
      login,
      logout,
      refreshIdentity,
      request,
    }),
    [
      activeTenantId,
      loading,
      login,
      logout,
      request,
      refreshIdentity,
      setActiveTenantId,
      tenants,
      user,
    ],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const context = useContext(AuthContext);
  if (!context) {
    throw new Error("useAuth must be used within AuthProvider");
  }
  return context;
}
