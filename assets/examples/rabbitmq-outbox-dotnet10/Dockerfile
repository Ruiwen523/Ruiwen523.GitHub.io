FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY OrderLab/OrderLab.csproj OrderLab/
COPY OrderApi/OrderApi.csproj OrderApi/
COPY NotificationWorker/NotificationWorker.csproj NotificationWorker/
RUN dotnet restore OrderApi/OrderApi.csproj \
    && dotnet restore NotificationWorker/NotificationWorker.csproj
COPY OrderLab/ OrderLab/
COPY OrderApi/ OrderApi/
COPY NotificationWorker/ NotificationWorker/
RUN dotnet publish OrderApi/OrderApi.csproj -c Release --no-restore -o /publish/api \
    && dotnet publish NotificationWorker/NotificationWorker.csproj -c Release --no-restore -o /publish/worker

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS order-api
WORKDIR /app
COPY --from=build /publish/api/ ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "OrderApi.dll"]

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS notification-worker
WORKDIR /app
COPY --from=build /publish/worker/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "NotificationWorker.dll"]
