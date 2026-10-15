
namespace MoonSharp.Interpreter
{
	/// <summary>
	/// A base class for many MoonSharp objects. 
	/// Helds a ReferenceID property which gets a different value for every object instance, for debugging
	/// purposes. Note that the ID is not assigned in a thread safe manner for speed reason, so the IDs
	/// are guaranteed to be unique only if everything is running on one thread at a time.
	/// </summary>
	public class RefIdObject
	{
		private static int s_RefIDCounter = 0;
		private int m_RefID = ++s_RefIDCounter;

		/// <summary>
		/// Gets the reference identifier.
		/// </summary>
		/// <value>
		/// The reference identifier.
		/// </value>
		public int ReferenceID { get { return m_RefID; } }


		/// <summary>
		/// Formats a string with a type name and a ref-id
		/// </summary>
		/// <param name="typeString">The type name.</param>
		/// <returns></returns>
		public string FormatTypeString(string typeString)
		{
			return string.Format("{0}: {1:X8}", typeString, m_RefID);
		}

		// Sadk.Lua fork: the number tostring shows, per script (FORK.md). Upstream showed m_RefID, a process-wide
		// counter of every table, closure, coroutine and CLR function ever created, whose value depends on what else
		// the process did; this one is assigned from the script's own counter the first time the script turns the
		// object into a string, and kept.
		private int m_ScriptNumber;

		/// <summary>
		/// Sadk.Lua fork: <c>typeString: XXXXXXXX</c> (the shape of MSVC's <c>%p</c> in Lua 5.0's <c>tostring</c>) with
		/// the object's stable per-script number; without a script, as <see cref="FormatTypeString(string)"/>.
		/// </summary>
		public string FormatTypeString(string typeString, Script script)
		{
			if (script == null)
				return FormatTypeString(typeString);
			if (m_ScriptNumber == 0)
				m_ScriptNumber = script.NextObjectNumber();
			return string.Format("{0}: {1:X8}", typeString, m_ScriptNumber);
		}

	}
}
