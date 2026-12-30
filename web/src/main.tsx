import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { createBrowserRouter, RouterProvider } from "react-router";
import "./index.css";
import { ApiError } from "./lib/api";
import { applyTheme } from "./lib/theme";
import { Incidents } from "./pages/incidents";
import { Landing } from "./pages/landing";
import { MonitorPage } from "./pages/monitor";
import { Monitors } from "./pages/monitors";
import { NotFound } from "./pages/not-found";
import { PublicStatusPage } from "./pages/public-status";
import { Settings } from "./pages/settings";
import { Shell } from "./pages/shell";
import { ConfirmEmail, Forgot, Login, Register, Reset } from "./pages/sign-in";
import { StatusPages } from "./pages/status-pages";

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
  { path: "/login", element: <Login /> },
  { path: "/register", element: <Register /> },
  { path: "/forgot", element: <Forgot /> },
  { path: "/reset", element: <Reset /> },
  { path: "/confirm", element: <ConfirmEmail /> },
  { path: "/status/:slug", element: <PublicStatusPage /> },
  {
    element: <Shell />,
    children: [
      { path: "/monitors", element: <Monitors /> },
      { path: "/monitors/:id", element: <MonitorPage /> },
      { path: "/incidents", element: <Incidents /> },
      { path: "/status-pages", element: <StatusPages /> },
      { path: "/settings", element: <Settings /> },
    ],
  },
  { path: "*", element: <NotFound /> },
]);

createRoot(document.getElementById("root")!).render(<StrictMode><QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider></StrictMode>);
