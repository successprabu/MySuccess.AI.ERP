FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /code
COPY src/Domain/ src/Domain/
COPY src/Api/ src/Api/
RUN dotnet publish src/Api/Api.csproj -c Release -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out/ .
USER $APP_UID
ENTRYPOINT ["dotnet","Api.dll"]
