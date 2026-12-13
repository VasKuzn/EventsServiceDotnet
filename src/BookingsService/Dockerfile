FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Directory.Build.props src/
COPY src/BookingsService/ src/BookingsService/
COPY src/EventsService.Contracts/ src/EventsService.Contracts/
RUN dotnet publish src/BookingsService/BookingsService.Presentation/BookingsService.Presentation.csproj -c Release -o /app/publish -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV Urls=http://+:8080
COPY --from=build /app/publish/ ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "BookingsService.Presentation.dll"]
