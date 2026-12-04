# NEXORA web application. Build context: the App/ folder.
#   docker build -t nexora/frontend:dev .
FROM node:22.15-alpine AS build
WORKDIR /app
COPY package.json package-lock.json .npmrc ./
RUN npm ci
COPY . .
RUN npm run build

# Unprivileged nginx (listens on 8080, runs as a non-root user; works with arbitrary UIDs on OpenShift).
FROM nginxinc/nginx-unprivileged:1.29-alpine AS final
COPY docker/default.conf.template /etc/nginx/templates/default.conf.template
COPY --chmod=0755 docker/40-nexora-env-config.sh /docker-entrypoint.d/40-nexora-env-config.sh
COPY --from=build --chown=101:0 /app/dist /usr/share/nginx/html
USER root
RUN chmod -R g+w /usr/share/nginx/html
USER 101
ENV NEXORA_API_BASE_URL=""
EXPOSE 8080
