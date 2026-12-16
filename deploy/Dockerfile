FROM --platform=$BUILDPLATFORM node:22-alpine AS ui
WORKDIR /ui
COPY --from=ui-src package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY --from=ui-src angular.json tsconfig.json tsconfig.app.json ./
COPY --from=ui-src src ./src
COPY --from=ui-src public ./public
RUN npx ng build --configuration production

FROM --platform=$BUILDPLATFORM node:22-alpine AS dino
WORKDIR /ui
COPY --from=dino-src package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY --from=dino-src angular.json tsconfig.json tsconfig.app.json ./
COPY --from=dino-src src ./src
COPY --from=dino-src public ./public
RUN npx ng build --configuration production --base-href /extinct/

FROM dino AS game
WORKDIR /ui
COPY --from=game-src package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY --from=game-src angular.json tsconfig.json tsconfig.app.json ./
COPY --from=game-src src ./src
COPY --from=game-src public ./public
RUN npx ng build --configuration production --base-href /game/

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS api
ARG TARGETARCH
WORKDIR /src
COPY AnimalDatabase.Api.csproj ./
RUN dotnet restore -a $TARGETARCH
COPY . .
RUN dotnet publish AnimalDatabase.Api.csproj -c Release -a $TARGETARCH --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_NOLOGO=1
RUN mkdir -p /app/media /tmp/animaldatabase-media && chown -R $APP_UID:$APP_UID /app/media /tmp/animaldatabase-media
COPY --from=api /out ./
COPY --from=ui /ui/dist/AnimalDatabaseProject/browser ./wwwroot
COPY --from=dino /ui/dist/AnimalDatabaseDinosaur/browser ./wwwroot/extinct
COPY --from=game /ui/dist/AnimalDatabaseGameUI/browser ./wwwroot/game
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AnimalDatabase.Api.dll"]
