import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AppShell, getTenantSwitchRedirect } from "./AppShell";

const authState = vi.hoisted(() => ({
  value: {
    user: {
      userId: "user-1",
      userName: "admin",
      displayName: "Admin",
      isPlatformAdmin: true,
      createdAt: "2026-12-01T00:00:00Z",
      tenantIds: ["tenant-a", "tenant-b"]
    },
    tenants: [
      { id: "tenant-a", name: "Tenant A" },
      { id: "tenant-b", name: "Tenant B" }
    ],
    activeTenantId: "tenant-a",
    setActiveTenantId: vi.fn(),
    logout: vi.fn()
  }
}));

vi.mock("../auth/AuthProvider", () => ({
  useAuth: () => authState.value
}));

describe("AppShell tenant switching", () => {
  beforeEach(() => {
    authState.value.setActiveTenantId.mockClear();
    authState.value.logout.mockClear();
  });

  it("returns dashboard detail routes to the dashboard list", () => {
    expect(getTenantSwitchRedirect("/dashboards/dashboard-a")).toBe(
      "/dashboards"
    );
    expect(getTenantSwitchRedirect("/dashboards")).toBeNull();
  });

  it("leaves a dashboard detail page when the tenant changes", () => {
    render(
      <MemoryRouter initialEntries={["/dashboards/dashboard-a"]}>
        <Routes>
          <Route element={<AppShell />}>
            <Route path="/dashboards" element={<div>Dashboard list</div>} />
            <Route
              path="/dashboards/:dashboardId"
              element={<div>Dashboard detail</div>}
            />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    fireEvent.mouseDown(
      screen.getByRole("combobox", { name: "选择租户" })
    );
    fireEvent.click(screen.getByRole("option", { name: "Tenant B" }));

    expect(authState.value.setActiveTenantId).toHaveBeenCalledWith("tenant-b");
    expect(screen.getByText("Dashboard list")).toBeInTheDocument();
  });
});
