# One container for the whole app: the React frontend is built and served by the ASP.NET Core API from the same
# origin, so the httpOnly auth cookie stays first-party and no CORS configuration is needed.

# ---- 1. Build the frontend ----
FROM node:20-bookworm-slim AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
# Same-origin API: the browser calls /api on whatever domain serves the app.
ENV VITE_API_BASE_URL=/api
RUN npm run build

# ---- 2. Build the backend ----
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS backend
WORKDIR /src
COPY backend/SchoolFeeBackend/SchoolFeeBackend.csproj backend/SchoolFeeBackend/
RUN dotnet restore backend/SchoolFeeBackend/SchoolFeeBackend.csproj
COPY backend/SchoolFeeBackend/ backend/SchoolFeeBackend/
RUN dotnet publish backend/SchoolFeeBackend/SchoolFeeBackend.csproj -c Release -o /app/publish --no-restore \
    # Development settings (local database password, dev JWT key) must never ship in the production image.
    && rm -f /app/publish/appsettings.Development.json

# ---- 3. Runtime image ----
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
COPY --from=backend /app/publish ./
COPY --from=frontend /src/frontend/dist ./wwwroot
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true
# Run as the image's built-in non-root user.
USER $APP_UID
EXPOSE 8080
# Hosting platforms such as Render pass the port to listen on in $PORT; default to 8080 elsewhere.
ENTRYPOINT ["sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT:-8080} exec dotnet SchoolFeeBackend.dll"]
