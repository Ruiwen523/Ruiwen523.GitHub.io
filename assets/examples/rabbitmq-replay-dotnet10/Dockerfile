FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ReplayLab/ReplayLab.csproj ReplayLab/
COPY OrderApi/OrderApi.csproj OrderApi/
COPY ReplayWorker/ReplayWorker.csproj ReplayWorker/
RUN dotnet restore OrderApi/OrderApi.csproj \
    && dotnet restore ReplayWorker/ReplayWorker.csproj
COPY ReplayLab/ ReplayLab/
COPY OrderApi/ OrderApi/
COPY ReplayWorker/ ReplayWorker/
RUN dotnet publish OrderApi/OrderApi.csproj -c Release --no-restore -o /publish/api \
    && dotnet publish ReplayWorker/ReplayWorker.csproj -c Release --no-restore -o /publish/worker

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS order-api
WORKDIR /app
COPY --from=build /publish/api/ ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "OrderApi.dll"]

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS replay-worker
WORKDIR /app
COPY --from=build /publish/worker/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "ReplayWorker.dll"]
