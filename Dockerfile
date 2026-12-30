FROM node:22-alpine AS web
WORKDIR /app/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --ignore-scripts
COPY web .
RUN npx vite build --outDir /out

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS api
WORKDIR /app
COPY src/TracePulse.Api/TracePulse.Api.csproj .
RUN dotnet restore
COPY src/TracePulse.Api .
RUN dotnet publish -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=api /out .
COPY --from=web /out wwwroot
# Without it, the database driver writes a warning at each start.
RUN apk add --no-cache krb5-libs
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# A user without rights, which comes with the image.
USER $APP_UID
ENTRYPOINT ["dotnet", "TracePulse.Api.dll"]
