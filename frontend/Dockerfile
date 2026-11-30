# MiniShop web — image nhiều tầng: Node (npm ci + vite build) → nginx non-root phục vụ SPA
# và proxy /api, /uploads, /health sang service `api` (CÙNG ORIGIN → cookie refresh SameSite=Strict hoạt động).
#
# Build context là thư mục frontend/:
#   docker build -t minishop-web:local frontend
#
# Không cần biến VITE_*: client gọi đường dẫn tương đối /api/v1 nên một image chạy được mọi môi trường.

# ── Tầng 1: build ───────────────────────────────────────────────────────────────────────────
# Cùng version Node với CI (.github/workflows/ci.yml) để `npm ci` + engine-strict cho kết quả giống nhau.
FROM node:22.23.5-alpine AS build
WORKDIR /app
ENV npm_config_update_notifier=false

# Chỉ copy file khai báo dependency trước → layer `npm ci` được cache khi chỉ đổi code.
COPY package.json package-lock.json .npmrc ./
# --ignore-scripts: không chạy install script của package (giảm rủi ro chuỗi cung ứng); binary native
# (esbuild, rollup, tailwind oxide) đến từ optionalDependencies theo nền tảng nên vẫn có.
RUN --mount=type=cache,id=minishop-npm,target=/root/.npm \
    npm ci --ignore-scripts --no-audit --no-fund

COPY . .
# Client API (src/shared/api/generated) đã được sinh sẵn và commit → không cần backend lúc build.
RUN npm run build

# ── Tầng 2: serve ───────────────────────────────────────────────────────────────────────────
# Bản "unprivileged" của nginx chính chủ: chạy bằng user nginx (uid 101), nghe cổng 8080 (không cần root).
# Dòng mainline (1.31.x, nginx.org khuyến nghị): bản stable 1.30.6 còn CVE CRITICAL đã có bản vá (Trivy, 11/2026).
FROM nginxinc/nginx-unprivileged:1.31.7-alpine AS final

# Image gốc thường chậm vá gói Alpine vài tuần → Trivy (CI, T6.6) báo HIGH/CRITICAL đã có bản vá.
# Nâng gói hệ điều hành lúc build (cần root), rồi trả về user nginx (uid 101) của image unprivileged.
# CI build tầng này với no-cache-filters=final để layer apk không bị cache cũ mãi.
USER root
RUN apk upgrade --no-cache
USER 101

COPY nginx/default.conf /etc/nginx/conf.d/default.conf
COPY nginx/security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY --from=build /app/dist /usr/share/nginx/html

EXPOSE 8080

# Image alpine có busybox wget. Kiểm tra chính nginx (trang SPA), không phụ thuộc API.
HEALTHCHECK --interval=10s --timeout=3s --start-period=5s --retries=3 \
  CMD ["wget", "-q", "--spider", "http://127.0.0.1:8080/"]
