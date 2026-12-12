namespace Contabot.Domain.SharedKernel;

/// <summary>Se ha roto una invariante de negocio. El mensaje es apto para mostrarlo al usuario.</summary>
public sealed class DomainException(string message) : Exception(message);
