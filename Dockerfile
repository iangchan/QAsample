# syntax=docker/dockerfile:1
#
# Multi-stage build: the SDK image compiles, a minimal distroless runtime image runs.
# Base images are pinned by digest so builds are reproducible; Dependabot bumps them.

ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0@sha256:cd28130a4da76d2dc11c360b6d9f18c673d6fe15252f91c073ba358a1318cfb0
# Azure Linux 3.0 distroless (ADR 0017): Microsoft maintains both the OS packages and .NET.
# "-extra" includes ICU and time zone data, which SqlClient and en-US currency formatting need.
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0-azurelinux3.0-distroless-extra@sha256:5efca42a75c78c16876e36912483be9152f5b26948a83500c364a2a0c9d61b04

FROM ${SDK_IMAGE} AS build
WORKDIR /src

# Restore first, from project files only, so the package layer is cached between code changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig dotnet-tools.json ./
COPY src/ContractDemo.Domain/ContractDemo.Domain.csproj src/ContractDemo.Domain/
COPY src/ContractDemo.Application/ContractDemo.Application.csproj src/ContractDemo.Application/
COPY src/ContractDemo.Infrastructure/ContractDemo.Infrastructure.csproj src/ContractDemo.Infrastructure/
COPY src/ContractDemo.Web/ContractDemo.Web.csproj src/ContractDemo.Web/
RUN dotnet restore src/ContractDemo.Web/ContractDemo.Web.csproj

COPY src/ src/
RUN dotnet publish src/ContractDemo.Web/ContractDemo.Web.csproj \
    --configuration Release --no-restore --output /app /p:UseAppHost=false

# The idempotent migration script for this exact build (spec DB-02). Shipping it inside the
# image means every digest carries the schema changes it needs, so the deploy pipeline can
# apply them when the digest is promoted or rolled back, days after CI ran. It only adds
# a text file to the runtime image; the EF tools stay in this build stage.
# The SET lines come first because sqlcmd connects with QUOTED_IDENTIFIER off, and SQL Server
# refuses to create filtered indexes without it. The script sets what it needs itself, so it
# runs the same whichever tool applies it. sed drops the UTF-8 byte order mark EF writes at
# the start of the file, which would otherwise end up after the SET lines as stray text.
RUN dotnet tool restore \
 && dotnet ef migrations script --idempotent \
    --project src/ContractDemo.Infrastructure \
    --startup-project src/ContractDemo.Infrastructure \
    --configuration Release --no-build \
    --output /tmp/migrations.sql \
 && { printf 'SET QUOTED_IDENTIFIER ON;\nSET ANSI_NULLS ON;\nGO\n\n'; sed '1s/^\xEF\xBB\xBF//' /tmp/migrations.sql; } > /app/migrations.sql

FROM ${RUNTIME_IMAGE} AS runtime

# Build metadata, reported by /version and the page footer (spec OPS-03, UI-04).
ARG APP_VERSION=0.1.0-local
ARG GIT_SHA=unknown
ARG BUILD_TIME=""
ARG CI_RUN_NUMBER=""
ENV App__Version=${APP_VERSION} \
    App__CommitSha=${GIT_SHA} \
    App__BuildTime=${BUILD_TIME} \
    App__CiRunNumber=${CI_RUN_NUMBER} \
    ASPNETCORE_HTTP_PORTS=8080

LABEL org.opencontainers.image.title="ContractDemo" \
      org.opencontainers.image.description="Contract lifecycle management (QA and DevOps portfolio system under test)" \
      org.opencontainers.image.licenses="MIT" \
      org.opencontainers.image.version="${APP_VERSION}" \
      org.opencontainers.image.revision="${GIT_SHA}"

WORKDIR /app
COPY --from=build /app .

# Distroless images have no shell or package manager and run as the non-root "app" user.
# No HEALTHCHECK: the image has no shell or curl, and Azure Container Apps probes
# /health/live and /health/ready over HTTP instead.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ContractDemo.Web.dll"]
