import { App as AntApp, ConfigProvider } from "antd";
import viVN from "antd/locale/vi_VN";
import { QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Navigate, Route, Routes, useParams } from "react-router-dom";
import dayjs from "dayjs";
import "dayjs/locale/vi";
import { LoginPage } from "./auth/LoginPage";
import { RequireAuth } from "./auth/RequireAuth";
import { AdminLayout, NotFound } from "./layout/AdminLayout";
import { KbEntityPage } from "./kb/KbEntityPage";
import { entityConfigs } from "./kb/entityConfigs";
import { ImportPage } from "./import/ImportPage";
import { DocumentsPage } from "./documents/DocumentsPage";
import { PlaygroundPage } from "./playground/PlaygroundPage";
import { ConversationsPage } from "./conversations/ConversationsPage";
import { ConversationDetailPage } from "./conversations/ConversationDetailPage";
import { DashboardPage } from "./dashboard/DashboardPage";
import { TicketsPage } from "./tickets/TicketsPage";
import { ReleasesPage } from "./releases/ReleasesPage";
import { isKbSlug } from "./layout/navigation";
import { createQueryClient } from "./queryClient";

dayjs.locale("vi");

export const routerFuture = { v7_startTransition: true, v7_relativeSplatPath: true } as const;

const queryClient = createQueryClient();

function KbRoute() {
  const { slug } = useParams();
  const config = isKbSlug(slug) ? entityConfigs[slug] : undefined;
  // key buộc dựng lại trang (và reset state) khi đổi slug.
  return config ? <KbEntityPage key={slug} config={config} /> : <NotFound />;
}

export function AppRoutes() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route element={<RequireAuth><AdminLayout /></RequireAuth>}>
        <Route path="/" element={<Navigate to="/dashboard" replace />} />
        <Route path="/dashboard" element={<DashboardPage />} />
        <Route path="/kb/:slug" element={<KbRoute />} />
        <Route path="/tai-lieu" element={<DocumentsPage />} />
        <Route path="/import" element={<ImportPage />} />
        <Route path="/hoi-thu" element={<PlaygroundPage />} />
        <Route path="/hoi-thoai" element={<ConversationsPage />} />
        <Route path="/hoi-thoai/:id" element={<ConversationDetailPage />} />
        <Route path="/ticket" element={<TicketsPage />} />
        <Route path="/releases" element={<ReleasesPage />} />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  );
}

export default function App() {
  return (
    <ConfigProvider locale={viVN}>
      {/* <AntApp> cho message/modal dùng ngữ cảnh (ngôn ngữ vi_VN, theme) qua App.useApp(). */}
      <AntApp>
        <QueryClientProvider client={queryClient}>
          <BrowserRouter future={routerFuture}>
            <AppRoutes />
          </BrowserRouter>
        </QueryClientProvider>
      </AntApp>
    </ConfigProvider>
  );
}
