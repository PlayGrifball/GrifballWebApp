# Reproducible: the same commit builds the same image, byte for byte (docs/reproducible-builds.md).
# The base images are pinned by digest (node from mirror.gcr.io, Google's mirror of Docker Hub: the same digest, the same
# bytes, and no Docker Hub 429 for anonymous pulls from the shared runners), npm installs exactly package-lock.json, and CI passes
# SOURCE_DATE_EPOCH (the commit's time) and rewrites the layers' timestamps to it.

# Stage 1
# Build on the build machine's own platform: the output is JavaScript, run by Node for each image
# platform (linux/amd64, linux/arm64; docker-publish.yml).
FROM --platform=$BUILDPLATFORM mirror.gcr.io/library/node:26.15.0-alpine@sha256:86e5f875d14818ce8131f24a3e8936c20694140045b8f03b645e60534852424e AS build
WORKDIR /usr/build
COPY package.json ./
COPY package-lock.json ./
RUN npm ci --force --ignore-scripts

COPY angular.json ./
COPY tsconfig.json ./
COPY tsconfig.app.json ./
COPY m3-theme.scss ./
COPY .postcssrc.json ./
COPY build-manifest.mjs ./
COPY src src
# browser/build-manifest.json: every served file's sha256, which CI attests and verify-site.mjs
# checks a live site against.
RUN npm run build && node build-manifest.mjs

# Stage 2
# The app's server (src/server.ts): the built files, the pages rendered on the server, and /api,
# /hub and /signin-discord passed on to the backend (API_URL). Bundled with everything it needs, so
# no node_modules. It listens on port 80 as nginx did, so it runs as root as nginx's master did; it
# writes nothing (a read-only root filesystem is fine).
FROM mirror.gcr.io/library/node:26.15.0-alpine@sha256:86e5f875d14818ce8131f24a3e8936c20694140045b8f03b645e60534852424e
# The commit, from CI (docker-publish.yml). Labels are part of the image, so they come from the
# commit alone: nothing here may depend on when or where it was built.
ARG SOURCE_REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/PlayGrifball/GrifballWebApp" \
      org.opencontainers.image.revision="${SOURCE_REVISION}" \
      org.opencontainers.image.title="GrifballWebApp client"
ENV NODE_ENV=production \
    PORT=80
WORKDIR /app
COPY --from=build /usr/build/dist/grifballwebapp.client ./

EXPOSE 80
CMD ["node", "server/server.mjs"]
