FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
RUN apt-get update -qq && apt-get install -y -qq clang zlib1g-dev >/dev/null
WORKDIR /src
COPY --from=nugets . /nugets
COPY . .
RUN cp nuget.docker.config nuget.config \
 && dotnet publish Marketplace.Api/Marketplace.Api.csproj -r linux-x64 -c Release -p:TreatWarningsAsErrors=false -o /app

FROM mcr.microsoft.com/dotnet/runtime-deps:11.0
WORKDIR /app
COPY --from=build /app/Marketplace.Api .
COPY --from=build /app/appsettings.json .
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["./Marketplace.Api"]
