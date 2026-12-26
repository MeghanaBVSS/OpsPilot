FROM node:22-bookworm-slim AS build
WORKDIR /web
COPY OpsPilot.Web/package*.json ./
RUN npm ci --no-fund --no-audit
COPY OpsPilot.Web/angular.json OpsPilot.Web/tsconfig*.json ./
COPY OpsPilot.Web/public/ public/
COPY OpsPilot.Web/src/ src/
ENV NG_BUILD_MAX_WORKERS=1 NODE_OPTIONS=--max-old-space-size=1536
RUN sed -i 's|https://localhost:7014/api|/api|g' src/index.html \
    && grep -q 'content="/api"' src/index.html \
    && npm run build

FROM nginx:stable-alpine AS runtime
RUN apk add --no-cache curl
COPY OpsPilot.Web/nginx.conf /etc/nginx/nginx.conf
COPY --from=build /web/dist/web/browser/ /srv/web/
EXPOSE 8443
ENTRYPOINT ["nginx", "-g", "daemon off;"]
