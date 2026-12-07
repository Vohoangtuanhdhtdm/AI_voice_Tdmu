import { Button, Layout, Menu, Typography, type MenuProps } from "antd";
import { Outlet, useLocation, useNavigate } from "react-router-dom";
import { useQueryClient } from "@tanstack/react-query";
import { useAuth } from "../auth/authStore";
import { KB_MENU_GROUPS, KB_TITLES, KB_UNGROUPED, type KbSlug } from "./navigation";

const kbItem = (slug: KbSlug) => ({
  key: `/kb/${slug}`,
  label: KB_TITLES[slug],
});

const items: MenuProps["items"] = [
  { key: "/dashboard", label: "Dashboard" },
  ...KB_MENU_GROUPS.map((g) => ({
    type: "group" as const,
    key: g.title,
    label: g.title,
    children: g.slugs.map(kbItem),
  })),
  ...KB_UNGROUPED.map(kbItem),
  { key: "/tai-lieu", label: "Tài liệu" },
  { key: "/import", label: "Nhập dữ liệu" },
  { key: "/hoi-thu", label: "Hỏi thử" },
  { key: "/hoi-thoai", label: "Hội thoại" },
  { key: "/ticket", label: "Ticket" },
  { key: "/releases", label: "Xuất bản" },
];

export function AdminLayout() {
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const { logout } = useAuth();
  const queryClient = useQueryClient();

  return (
    <Layout style={{ minHeight: "100vh" }}>
      <Layout.Header style={{ display: "flex", alignItems: "center", justifyContent: "space-between" }}>
        <Typography.Title level={4} style={{ color: "#fff", margin: 0 }}>
          Quản trị tri thức tuyển sinh TDMU
        </Typography.Title>
        <Button
          onClick={() => {
            // Không để dữ liệu của phiên trước trong cache cho người đăng nhập sau.
            queryClient.clear();
            logout();
            navigate("/login");
          }}
        >
          Đăng xuất
        </Button>
      </Layout.Header>
      <Layout>
        <Layout.Sider width={240} theme="light">
          <Menu mode="inline" items={items} selectedKeys={[pathname.startsWith("/hoi-thoai") ? "/hoi-thoai" : pathname]} onClick={({ key }) => navigate(key)} />
        </Layout.Sider>
        <Layout.Content style={{ padding: 24 }}>
          <Outlet />
        </Layout.Content>
      </Layout>
    </Layout>
  );
}

export function NotFound() {
  return <Typography.Title level={3}>Không tìm thấy trang</Typography.Title>;
}
