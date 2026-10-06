FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY --from=nugets . /nugets
COPY . .
RUN cp nuget.docker.config nuget.config \
 && dotnet publish Social.LoadTest/Social.LoadTest.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Social.LoadTest.dll"]
