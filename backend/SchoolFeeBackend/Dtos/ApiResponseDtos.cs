namespace SchoolFeeBackend.Dtos;

// Small response bodies that endpoints used to build as anonymous objects. Named records give them an OpenAPI schema
// (frontend/openapi.json); the JSON is unchanged.

/// <summary>GET /api/health.</summary>
public record HealthResponse(string Status, string Environment);

/// <summary>POST /api/auth/login and GET /api/auth/me: <c>{ user }</c>. The token itself travels only in the httpOnly cookie.</summary>
public record AuthUserResponse(AuthUserDto User);

/// <summary><c>{ success: true }</c> (logout, school and class delete).</summary>
public record SuccessResponse(bool Success);

/// <summary><c>{ message }</c>: a student delete confirmation, or why a request conflicts with existing data (409).</summary>
public record MessageResponse(string Message);

/// <summary>multipart/form-data body of POST /api/students/import: the .xlsx/.xls/.csv file (only the first file is read).</summary>
public record StudentImportForm(IFormFile File);

/// <summary><c>{ error }</c>: a request the endpoint rejects outright (e.g. an import without a file).</summary>
public record ErrorResponse(string Error);
