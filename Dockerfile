# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy project file
COPY ["Rise.API.csproj", "./"]

# Restore dependencies
RUN dotnet restore "Rise.API.csproj"

# Copy source code
COPY . .

# Build the application
RUN dotnet build "Rise.API.csproj" -c Release -o /app/build

# Publish
RUN dotnet publish "Rise.API.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app

# Copy published application from build stage
COPY --from=build /app/publish .

# Expose port
EXPOSE 5000

# Set environment variable
ENV ASPNETCORE_URLS=http://+:5000

# Health check
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD curl -f http://localhost:5000/health || exit 1

# Run application
ENTRYPOINT ["dotnet", "Rise.API.dll"]
