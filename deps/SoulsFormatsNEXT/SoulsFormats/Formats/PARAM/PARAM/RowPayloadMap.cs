using System;
using System.Collections.Generic;
namespace SoulsFormats
{
    public partial class PARAM
    {
        private long RawDataLimit;

        public Dictionary<int,int> StrictPackedRowOffsets(int fileLength)
        {
            if (HeaderlessRows || UnnamedRows || Rows.Count<2 || DetectedSize<=0 || DetectedSize>65536)
                throw new FormatException("PARAM has no confirmed packed fixed-row layout.");
            var offsets=new Dictionary<int,int>();
            long previous=-1;
            foreach (var row in Rows)
            {
                if (row.DataOffset<0x30 || row.DataOffset + DetectedSize>fileLength || row.DataOffset + DetectedSize>RawDataLimit ||
                    (previous>=0 && row.DataOffset-previous!=DetectedSize) ||
                    offsets.ContainsKey(row.ID))
                    throw new FormatException("PARAM rows are not unique and contiguous.");
                offsets.Add(row.ID,checked((int)row.DataOffset));
                previous=row.DataOffset;
            }
            return offsets;
        }
    }
}
