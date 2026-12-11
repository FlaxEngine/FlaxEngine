// Copyright (c) Wojciech Figat. All rights reserved.

using System.Reflection.Metadata;
using System.Runtime.CompilerServices;

namespace FlaxEngine
{
    partial struct Timer
    {
        /// <summary>
        /// The default <see cref="Timer"/>.
        /// </summary>
        public static Timer Default => new Timer(0);

        /// <summary>
        /// Initializes a new instance of the <see cref="Timer" /> struct.
        /// </summary>
        /// <param name="handle">The handle.</param>
        public Timer(uint handle)
        {
            Handle = handle;
        }

        /// <summary>
        /// Implicit cast operator from timer to handle.
        /// </summary>
        /// <param name="value">Timer</param>
        /// <returns>Handle</returns>
        public static implicit operator uint(Timer value)
        {
            return value.Handle;
        }

        /// <summary>
        /// Implicit cast operator from handle to timer.
        /// </summary>
        /// <param name="value">Handle</param>
        /// <returns>Timer</returns>
        public static implicit operator Timer(uint value)
        {
            return new Timer(value);
        }

        /// <summary>
        /// Checks if timer is valid.
        /// </summary>
        /// <param name="timer">The timer to check.</param>
        /// <returns>True if timer is valid, otherwise false.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator bool(Timer timer)
        {
            return timer.Handle != 0;
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return (int)Handle;
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return Handle.ToString();
        }
    }
}
