FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ReportJobs/ReportJobs.csproj ReportJobs/
COPY ReportApi/ReportApi.csproj ReportApi/
COPY ReportWorker/ReportWorker.csproj ReportWorker/
RUN dotnet restore ReportApi/ReportApi.csproj \
    && dotnet restore ReportWorker/ReportWorker.csproj
COPY ReportJobs/ ReportJobs/
COPY ReportApi/ ReportApi/
COPY ReportWorker/ ReportWorker/
RUN dotnet publish ReportApi/ReportApi.csproj -c Release --no-restore -o /publish/api \
    && dotnet publish ReportWorker/ReportWorker.csproj -c Release --no-restore -o /publish/worker

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS report-api
WORKDIR /app
COPY --from=build /publish/api/ ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ReportApi.dll"]

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS report-worker
WORKDIR /app
COPY --from=build /publish/worker/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "ReportWorker.dll"]
