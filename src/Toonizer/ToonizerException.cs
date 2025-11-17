namespace Toonizer;

/// <summary>
/// Represents errors that occur while encoding or decoding TOON documents.
/// </summary>
public class ToonizerException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ToonizerException"/> class.
    /// </summary>
    public ToonizerException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ToonizerException"/> class with a message.
    /// </summary>
    /// <param name="message">Human readable description of the error.</param>
    public ToonizerException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ToonizerException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">Human readable description of the error.</param>
    /// <param name="innerException">Original exception that triggered the failure.</param>
    public ToonizerException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
