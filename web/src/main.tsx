import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { createBrowserRouter, RouterProvider } from "react-router";
import "./index.css";
import { ApiError } from "./lib/api";
import { applyTheme } from "./lib/theme";
import { Connect } from "./pages/connect";
import { Goals } from "./pages/goals";
import { IncidentPage, Incidents } from "./pages/incidents";
import { Landing } from "./pages/landing";
import { Logs } from "./pages/logs";
import { MaintenancePage } from "./pages/maintenance";
import { MonitorPage } from "./pages/monitor";
import { Monitors } from "./pages/monitors";
import { NotFound } from "./pages/not-found";
import { Overview } from "./pages/overview";
import { Photos } from "./pages/photos";
import { PublicStatusPage } from "./pages/public-status";
import { ServicePage, Services } from "./pages/services";
import { Settings } from "./pages/settings";
import { Shell } from "./pages/shell";
import { ConfirmEmail, Forgot, Login, Register, Reset } from "./pages/sign-in";
import { StatusPages } from "./pages/status-pages";
import { TeamPage } from "./pages/team";
import { TestEditor, TestPage, Tests } from "./pages/tests";
import { TracePage, Traces } from "./pages/traces";

applyTheme();

// When the session has ended, the next look at the account sends the person to the sign-in page.
const onError = (error: unknown) => { if (error instanceof ApiError && error.status === 401) client.setQueryData(["me"], null); };
const client: QueryClient = new QueryClient({
  queryCache: new QueryCache({ onError }),
  mutationCache: new MutationCache({ onError }),
  defaultOptions: { queries: { retry: (count, error) => count < 2 && !(error instanceof ApiError && error.status >= 400 && error.status < 500) } },
});

const router = createBrowserRouter([
  { path: "/", element: <Landing /> },
  { path: "/photos", element: <Photos /> },
  { path: "/login", element: <Login /> },
  { path: "/register", element: <Register /> },
  { path: "/forgot", element: <Forgot /> },
  { path: "/reset", element: <Reset /> },
  { path: "/confirm", element: <ConfirmEmail /> },
  { path: "/status/:slug", element: <PublicStatusPage /> },
  {
    element: <Shell />,
    children: [
      { path: "/overview", element: <Overview /> },
      { path: "/services", element: <Services /> },
      { path: "/services/:name", element: <ServicePage /> },
      { path: "/traces", element: <Traces /> },
      { path: "/traces/:id", element: <TracePage /> },
      { path: "/logs", element: <Logs /> },
      { path: "/goals", element: <Goals /> },
      { path: "/tests", element: <Tests /> },
      { path: "/tests/:id", element: <TestPage /> },
      { path: "/tests/:id/edit", element: <TestEditor /> },
      { path: "/maintenance", element: <MaintenancePage /> },
      { path: "/connect", element: <Connect /> },
      { path: "/team", element: <TeamPage /> },
      { path: "/monitors", element: <Monitors /> },
      { path: "/monitors/:id", element: <MonitorPage /> },
      { path: "/incidents", element: <Incidents /> },
      { path: "/incidents/:id", element: <IncidentPage /> },
      { path: "/status-pages", element: <StatusPages /> },
      { path: "/settings", element: <Settings /> },
    ],
  },
  { path: "*", element: <NotFound /> },
]);

createRoot(document.getElementById("root")!).render(<StrictMode><QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider></StrictMode>);
