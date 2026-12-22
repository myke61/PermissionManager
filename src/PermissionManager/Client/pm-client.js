/*!
 * PermissionManager frontend client (pm-client.js)
 * Login, automatic token refresh, permission checks (can), and show/hide helpers for the UI.
 * Works as a plain <script> (window.PermissionManagerClient) or as a module (import / require).
 * The server still checks every request; this file only makes the frontend easier.
 */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else if (typeof define === "function" && define.amd) define([], factory);
  else root.PermissionManagerClient = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";

  // Address the script was loaded from (when served by the package at /pm-client.js) → default API base.
  var scriptOrigin = (function () {
    try {
      var s = typeof document !== "undefined" && document.currentScript;
      return s && s.src ? new URL(s.src).origin : "";
    } catch (e) { return ""; }
  })();

  /** Error thrown by api() and the auth helpers. */
  function PmError(message, status, code, data) {
    var err = new Error(message);
    err.name = "PmError";
    err.status = status;
    err.code = code || null;
    err.details = (data && data.details) || null;
    err.permission = (data && data.permission) || null;
    err.retryAfterSeconds = (data && data.retryAfterSeconds) || null;
    err.data = data || null;
    return err;
  }

  function memoryStorage() {
    var map = {};
    return {
      getItem: function (k) { return Object.prototype.hasOwnProperty.call(map, k) ? map[k] : null; },
      setItem: function (k, v) { map[k] = String(v); },
      removeItem: function (k) { delete map[k]; }
    };
  }

  function pickStorage(option) {
    if (option && typeof option === "object") return option;
    try {
      if (option === "session" && typeof sessionStorage !== "undefined") return sessionStorage;
      if ((option === undefined || option === "local") && typeof localStorage !== "undefined") return localStorage;
    } catch (e) { /* storage blocked (private mode etc.) */ }
    return memoryStorage();
  }

  function splitList(value) {
    return String(value || "").split(",").map(function (s) { return s.trim(); }).filter(Boolean);
  }

  function create(options) {
    options = options || {};
    var baseUrl = (options.baseUrl || (scriptOrigin ? scriptOrigin + "/api/pm" : "/api/pm")).replace(/\/+$/, "");
    var storage = pickStorage(options.storage);
    var storageKey = options.storageKey || "pm_session";
    var refreshBeforeMs = (options.refreshBeforeSeconds == null ? 30 : options.refreshBeforeSeconds) * 1000;
    var fetchImpl = options.fetch || (typeof fetch !== "undefined" ? fetch.bind(typeof window !== "undefined" ? window : undefined) : null);
    if (!fetchImpl) throw new Error("pm-client: fetch is not available; pass options.fetch.");

    var session = readSession();   // { accessToken, expiresAt, refreshToken, refreshTokenExpiresAt, userName }
    var user = null;               // { id, userName, isSuperAdmin, roles, permissions }
    var permissionSet = new Set();
    var roleSet = new Set();
    var listeners = [];
    var refreshing = null;
    var loadingUser = null;

    // ---------------- session storage ----------------
    function readSession() {
      try {
        var raw = storage.getItem(storageKey);
        return raw ? JSON.parse(raw) : null;
      } catch (e) { return null; }
    }

    function saveSession(s) {
      session = s;
      try {
        if (s) storage.setItem(storageKey, JSON.stringify(s));
        else storage.removeItem(storageKey);
      } catch (e) { /* ignore */ }
    }

    function setUser(u) {
      user = u ? {
        id: u.id, userName: u.userName, isSuperAdmin: !!u.isSuperAdmin,
        roles: (u.roles || []).slice(), permissions: (u.permissions || []).slice()
      } : null;
      permissionSet = new Set(user ? user.permissions : []);
      roleSet = new Set(user ? user.roles : []);
    }

    function emit(reason) {
      var snapshot = state();
      listeners.slice().forEach(function (fn) {
        try { fn(snapshot, reason); } catch (e) { if (typeof console !== "undefined") console.error(e); }
      });
    }

    var snapshotCache = null;
    function state() {
      if (!snapshotCache || snapshotCache._user !== user || snapshotCache._session !== session) {
        snapshotCache = { isAuthenticated: !!session, user: user, _user: user, _session: session };
      }
      return snapshotCache;
    }

    function clear(reason) {
      saveSession(null);
      setUser(null);
      emit(reason || "logout");
    }

    // Logout / login in another tab
    if (typeof window !== "undefined" && window.addEventListener && storage === (typeof localStorage !== "undefined" ? localStorage : null)) {
      window.addEventListener("storage", function (e) {
        if (e.key !== storageKey) return;
        session = readSession();
        if (!session) { setUser(null); emit("logout"); }
        else { loadUser().catch(function () {}); }
      });
    }

    // ---------------- HTTP ----------------
    function url(path) {
      if (/^https?:\/\//i.test(path)) return path;
      return baseUrl + (path.charAt(0) === "/" ? path : "/" + path);
    }

    function readJson(res) {
      return res.text().then(function (text) {
        if (!text) return null;
        try { return JSON.parse(text); } catch (e) { return { error: text }; }
      });
    }

    function toError(res, data) {
      var message = (data && (data.error || data.title)) || ("Request failed (" + res.status + ")");
      return PmError(message, res.status, data && data.code, data);
    }

    function rawJson(method, path, body, token) {
      var headers = { "Accept": "application/json" };
      if (body !== undefined) headers["Content-Type"] = "application/json";
      if (token) headers["Authorization"] = "Bearer " + token;
      return fetchImpl(url(path), {
        method: method,
        headers: headers,
        body: body === undefined ? undefined : JSON.stringify(body)
      }).then(function (res) {
        return readJson(res).then(function (data) {
          if (!res.ok) throw toError(res, data);
          return data;
        });
      });
    }

    function storeLogin(data) {
      saveSession({
        accessToken: data.accessToken,
        expiresAt: data.expiresAt,
        refreshToken: data.refreshToken || null,
        refreshTokenExpiresAt: data.refreshTokenExpiresAt || null,
        userName: data.userName
      });
    }

    /** Gets a new access token with the refresh token. Concurrent calls share one request. */
    function refresh() {
      if (!session || !session.refreshToken) return Promise.reject(PmError("No refresh token.", 401, "session_expired"));
      if (refreshing) return refreshing;
      var token = session.refreshToken;
      refreshing = rawJson("POST", "/auth/refresh", { refreshToken: token })
        .then(function (data) { storeLogin(data); emit("refresh"); return session.accessToken; })
        .catch(function (err) {
          if (err.status === 401 || err.status === 404) {
            clear("expired");
            if (options.onSessionExpired) options.onSessionExpired();
            throw PmError("Session expired.", 401, "session_expired");
          }
          throw err;
        })
        .then(function (v) { refreshing = null; return v; }, function (e) { refreshing = null; throw e; });
      return refreshing;
    }

    function expiresSoon() {
      if (!session || !session.expiresAt) return false;
      return new Date(session.expiresAt).getTime() - Date.now() < refreshBeforeMs;
    }

    /** A valid access token (refreshed first if it is about to expire), or null when signed out. */
    function getAccessToken() {
      if (!session) return Promise.resolve(null);
      if (expiresSoon() && session.refreshToken) return refresh();
      return Promise.resolve(session.accessToken);
    }

    /**
     * fetch() with the Bearer token added. Refreshes the token before it expires,
     * and once more (then retries) if the server answers 401.
     */
    function authFetch(input, init) {
      init = init || {};
      return getAccessToken().then(function (token) {
        return fetchImpl(input, withToken(init, token)).then(function (res) {
          if (res.status !== 401 || !session || !session.refreshToken) return res;
          return refresh().then(function (newToken) {
            return fetchImpl(input, withToken(init, newToken));
          }, function () { return res; });
        });
      });
    }

    function withToken(init, token) {
      var headers = new Headers(init.headers || {});
      if (token) headers.set("Authorization", "Bearer " + token);
      var copy = {};
      for (var k in init) if (Object.prototype.hasOwnProperty.call(init, k)) copy[k] = init[k];
      copy.headers = headers;
      return copy;
    }

    /**
     * JSON helper for your own API: api("GET", "https://api.example.com/api/products").
     * Relative paths ("/products") are resolved against apiUrl (options.apiUrl, default: same origin).
     * Throws PmError with status / code (forbidden, rate_limited, ...) when the response is not OK.
     */
    function api(method, path, body) {
      var target = /^https?:\/\//i.test(path) ? path : (options.apiUrl || "").replace(/\/+$/, "") + path;
      var headers = { "Accept": "application/json" };
      if (body !== undefined) headers["Content-Type"] = "application/json";
      return authFetch(target, {
        method: method,
        headers: headers,
        body: body === undefined ? undefined : JSON.stringify(body)
      }).then(function (res) {
        if (res.status === 204) return null;
        return readJson(res).then(function (data) {
          if (!res.ok) throw toError(res, data);
          return data;
        });
      });
    }

    // ---------------- auth ----------------
    /** login("ali", "Sifre123") — works for user name, email and "user name or email" modes. */
    function login(identifier, password) {
      if (identifier && typeof identifier === "object") {
        password = identifier.password;
        identifier = identifier.userName || identifier.email;
      }
      return rawJson("POST", "/auth/login", { userName: identifier, email: identifier, password: password })
        .then(function (data) {
          storeLogin(data);
          return loadUser();
        })
        .then(function (u) { emit("login"); return u; });
    }

    /** Calls a PermissionManager endpoint as the signed-in user (token added, refreshed on 401). */
    function pm(method, path, body) { return api(method, baseUrl + path, body); }

    var sessions = {
      /** Open sessions of the signed-in user; isCurrent marks this device. */
      list: function () { return pm("GET", "/auth/sessions"); },
      /** Signs out one session (that device loses access right away). */
      revoke: function (id) { return pm("DELETE", "/auth/sessions/" + encodeURIComponent(id)).then(function () {}); },
      /** Signs out every other session. Resolves with the number closed. */
      revokeOthers: function () { return pm("POST", "/auth/sessions/revoke-others").then(function (r) { return r ? r.revoked : 0; }); }
    };

    function logout() {
      var token = session && session.refreshToken;
      clear("logout");
      if (!token) return Promise.resolve();
      return rawJson("POST", "/auth/logout", { refreshToken: token }).then(function () {}, function () {});
    }

    /** Loads the signed-in user's roles and permissions (GET /auth/me). */
    function loadUser() {
      if (!session) { setUser(null); return Promise.resolve(null); }
      if (loadingUser) return loadingUser;
      loadingUser = getAccessToken()
        .then(function (token) { return rawJson("GET", "/auth/me", undefined, token); })
        .catch(function (err) {
          if (err.status !== 401 || !session || !session.refreshToken) throw err;
          return refresh().then(function (token) { return rawJson("GET", "/auth/me", undefined, token); });
        })
        .then(function (me) { setUser(me); emit("user"); return user; })
        .catch(function (err) {
          if (err.status === 401) { clear("expired"); if (options.onSessionExpired) options.onSessionExpired(); return null; }
          throw err;
        })
        .then(function (v) { loadingUser = null; return v; }, function (e) { loadingUser = null; throw e; });
      return loadingUser;
    }

    /** Call once at startup: restores the stored session and loads permissions. */
    function init() { return loadUser(); }

    function changePassword(currentPassword, newPassword) {
      return getAccessToken().then(function (token) {
        return rawJson("POST", "/auth/change-password", { currentPassword: currentPassword, newPassword: newPassword }, token);
      }).then(function (data) {
        if (data && data.accessToken) { storeLogin(data); emit("refresh"); }
        return data;
      });
    }

    function forgotPassword(identifier, language) {
      return rawJson("POST", "/auth/forgot-password", { userName: identifier, email: identifier, language: language || null })
        .then(function () {});
    }

    function resetPassword(token, newPassword) {
      return rawJson("POST", "/auth/reset-password", { token: token, newPassword: newPassword }).then(function () {});
    }

    // ---------------- permissions ----------------
    /** can("Products.Delete") → true when the user has it (SuperAdmin: always true). */
    function can(permission) {
      if (!user) return false;
      return user.isSuperAdmin || permissionSet.has(permission);
    }
    function canAny() {
      var keys = flatten(arguments);
      return keys.length === 0 ? !!user : keys.some(can);
    }
    function canAll() { return flatten(arguments).every(can); }
    function hasRole(name) { return !!user && roleSet.has(name); }

    function flatten(args) {
      var out = [];
      Array.prototype.forEach.call(args, function (a) { out = out.concat(Array.isArray(a) ? a : splitList(a)); });
      return out;
    }

    // ---------------- DOM helpers ----------------
    var SELECTOR = "[data-pm-permission],[data-pm-permission-all],[data-pm-role],[data-pm-authenticated],[data-pm-anonymous]";

    function allowed(el) {
      var d = el.dataset;
      if (d.pmAuthenticated !== undefined && !user) return false;
      if (d.pmAnonymous !== undefined && user) return false;
      if (d.pmPermission !== undefined && !canAny(splitList(d.pmPermission))) return false;
      if (d.pmPermissionAll !== undefined && !(user && canAll(splitList(d.pmPermissionAll)))) return false;
      if (d.pmRole !== undefined && !(user && (user.isSuperAdmin || splitList(d.pmRole).some(hasRole)))) return false;
      return true;
    }

    function applyTo(el) {
      var ok = allowed(el);
      if (el.dataset.pmMode === "disable") {
        if ("disabled" in el) el.disabled = !ok;
        if (ok) el.removeAttribute("aria-disabled"); else el.setAttribute("aria-disabled", "true");
        el.classList.toggle("pm-disabled", !ok);
      } else {
        el.hidden = !ok;
      }
    }

    /**
     * Shows/hides elements by permission:
     *   <button data-pm-permission="Products.Delete">Sil</button>          (any of a comma list)
     *   <div data-pm-permission-all="Orders.GetAll,Orders.Cancel">...</div>   (all of them)
     *   <a data-pm-role="Muhasebe">...</a>  <nav data-pm-authenticated>  <form data-pm-anonymous>
     *   data-pm-mode="disable" → disabled instead of hidden.
     */
    function applyPermissions(rootEl) {
      rootEl = rootEl || document;
      if (rootEl.nodeType === 1 && rootEl.matches(SELECTOR)) applyTo(rootEl);
      Array.prototype.forEach.call(rootEl.querySelectorAll(SELECTOR), applyTo);
    }

    /** applyPermissions + keeps it up to date on login/logout and for elements added later. Returns a stop function. */
    function bindDom(rootEl) {
      rootEl = rootEl || document;
      var target = rootEl.nodeType === 9 ? rootEl.documentElement : rootEl;
      applyPermissions(rootEl);
      var off = subscribe(function () { applyPermissions(rootEl); });
      var observer = null;
      if (typeof MutationObserver !== "undefined") {
        observer = new MutationObserver(function (records) {
          records.forEach(function (r) {
            Array.prototype.forEach.call(r.addedNodes, function (n) { if (n.nodeType === 1) applyPermissions(n); });
          });
        });
        observer.observe(target, { childList: true, subtree: true });
      }
      return function () { off(); if (observer) observer.disconnect(); };
    }

    // ---------------- subscriptions ----------------
    /** Calls fn(state, reason) on login, logout, refresh, user loaded and session expiry. Returns unsubscribe. */
    function subscribe(fn) {
      listeners.push(fn);
      return function () { listeners = listeners.filter(function (l) { return l !== fn; }); };
    }

    return {
      login: login,
      sessions: sessions,
      logout: logout,
      init: init,
      loadUser: loadUser,
      refresh: refresh,
      getAccessToken: getAccessToken,
      fetch: authFetch,
      api: api,
      changePassword: changePassword,
      forgotPassword: forgotPassword,
      resetPassword: resetPassword,
      can: can,
      canAny: canAny,
      canAll: canAll,
      hasRole: hasRole,
      applyPermissions: applyPermissions,
      bindDom: bindDom,
      subscribe: subscribe,
      onChange: subscribe,
      getState: state,
      get user() { return user; },
      get isAuthenticated() { return !!session; },
      get isSuperAdmin() { return !!user && user.isSuperAdmin; },
      get permissions() { return user ? user.permissions.slice() : []; },
      get baseUrl() { return baseUrl; }
    };
  }

  return { create: create, PmError: PmError, version: "1.1.0" };
});
