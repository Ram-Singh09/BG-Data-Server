# Stage 1: Build and publish using the .NET 10 SDK
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project file first to cache NuGet restore layer
COPY ["Relay Server.csproj", "./"]
RUN dotnet restore "Relay Server.csproj"

# Copy remaining source files and publish in Release mode
COPY . ./
RUN dotnet publish "Relay Server.csproj" -c Release -o /app/publish --no-restore

# Stage 2: Lightweight ASP.NET Core 10 runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Render injects the PORT env var dynamically; default to 8080 locally
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish ./

ENTRYPOINT ["dotnet", "Relay Server.dll"]