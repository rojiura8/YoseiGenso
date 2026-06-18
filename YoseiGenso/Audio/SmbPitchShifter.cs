using System;

namespace YoseiGenso.Audio
{
    // C# port of Stephan M. Bernsee's Pitch Shifting algorithm
    public class SmbPitchShifter
    {
        private static int MAX_FRAME_LENGTH = 8192;
        private float[] gInFIFO = new float[MAX_FRAME_LENGTH];
        private float[] gOutFIFO = new float[MAX_FRAME_LENGTH];
        private float[] gFFTworksp = new float[2 * MAX_FRAME_LENGTH];
        private float[] gLastPhase = new float[MAX_FRAME_LENGTH / 2 + 1];
        private float[] gSumPhase = new float[MAX_FRAME_LENGTH / 2 + 1];
        private float[] gOutputAccum = new float[2 * MAX_FRAME_LENGTH];
        private float[] gAnaFreq = new float[MAX_FRAME_LENGTH];
        private float[] gAnaMagn = new float[MAX_FRAME_LENGTH];
        private float[] gSynFreq = new float[MAX_FRAME_LENGTH];
        private float[] gSynMagn = new float[MAX_FRAME_LENGTH];
        private long gRover = 0;

        public void PitchShift(float pitchShift, long numSampsToProcess, long sampleRate, float[] indata, float[] outdata)
        {
            int fftFrameSize = 2048;
            // 🚨【高音質化】オーバーサンプリング精度を 4 から 8 に倍増。シャワシャワとしたザラつきを大幅に抑えます。
            int osamp = 8;
            double stepSize = fftFrameSize / osamp;
            double freqPerBin = sampleRate / (double)fftFrameSize;
            double expct = 2.0 * Math.PI * stepSize / fftFrameSize;
            long inFifoLatency = fftFrameSize - (long)stepSize;
            if (gRover == 0) gRover = inFifoLatency;

            for (int i = 0; i < numSampsToProcess; i++)
            {
                gInFIFO[gRover] = indata[i];
                outdata[i] = gOutFIFO[gRover - inFifoLatency];
                gRover++;

                if (gRover >= fftFrameSize)
                {
                    gRover = inFifoLatency;
                    for (int k = 0; k < fftFrameSize; k++)
                    {
                        double window = -.5 * Math.Cos(2.0 * Math.PI * (double)k / (double)fftFrameSize) + .5;
                        gFFTworksp[2 * k] = (float)(gInFIFO[k] * window);
                        gFFTworksp[2 * k + 1] = 0.0f;
                    }

                    ShortTimeFourierTransform(gFFTworksp, fftFrameSize, -1);

                    for (int k = 0; k <= fftFrameSize / 2; k++)
                    {
                        double real = gFFTworksp[2 * k];
                        double imag = gFFTworksp[2 * k + 1];
                        double magn = 2.0 * Math.Sqrt(real * real + imag * imag);
                        double phase = Math.Atan2(imag, real);

                        double tmp = phase - gLastPhase[k];
                        gLastPhase[k] = (float)phase;

                        tmp -= (double)k * expct;
                        int qpd = (int)(tmp / Math.PI);
                        if (qpd >= 0) qpd += qpd & 1; else qpd -= qpd & 1;
                        tmp -= Math.PI * (double)qpd;
                        tmp = osamp * tmp / (2.0 * Math.PI);
                        tmp = (double)k * freqPerBin + tmp * freqPerBin;

                        gAnaMagn[k] = (float)magn;
                        gAnaFreq[k] = (float)tmp;
                    }

                    Array.Clear(gSynMagn, 0, fftFrameSize);
                    Array.Clear(gSynFreq, 0, fftFrameSize);

                    for (int k = 0; k <= fftFrameSize / 2; k++)
                    {
                        int index = (int)(k * pitchShift);
                        if (index <= fftFrameSize / 2)
                        {
                            gSynMagn[index] += gAnaMagn[k];
                            gSynFreq[index] = gAnaFreq[k] * pitchShift;
                        }
                    }

                    for (int k = 0; k <= fftFrameSize / 2; k++)
                    {
                        double magn = gSynMagn[k];
                        double tmp = gSynFreq[k];
                        tmp -= (double)k * freqPerBin;
                        tmp /= freqPerBin;
                        tmp = 2.0 * Math.PI * tmp / osamp;
                        tmp += (double)k * expct;
                        gSumPhase[k] += (float)tmp;
                        double phase = gSumPhase[k];

                        gFFTworksp[2 * k] = (float)(magn * Math.Cos(phase));
                        gFFTworksp[2 * k + 1] = (float)(magn * Math.Sin(phase));
                    }

                    for (int k = fftFrameSize / 2 + 1; k < fftFrameSize; k++)
                    {
                        gFFTworksp[2 * k] = 0.0f;
                        gFFTworksp[2 * k + 1] = 0.0f;
                    }

                    ShortTimeFourierTransform(gFFTworksp, fftFrameSize, 1);

                    for (int k = 0; k < fftFrameSize; k++)
                    {
                        double window = -.5 * Math.Cos(2.0 * Math.PI * (double)k / (double)fftFrameSize) + .5;
                        gOutputAccum[k] += (float)(2.0 * window * gFFTworksp[2 * k] / (fftFrameSize * osamp));
                    }

                    for (int k = 0; k < stepSize; k++) gOutFIFO[k] = gOutputAccum[k];
                    Array.Copy(gOutputAccum, (int)stepSize, gOutputAccum, 0, fftFrameSize);
                    Array.Copy(gInFIFO, (int)stepSize, gInFIFO, 0, inFifoLatency);
                }
            }
        }

        private void ShortTimeFourierTransform(float[] fftBuffer, long fftFrameSize, long sign)
        {
            float wr, wi, arg, wa, wb, tr, ti, ur, ui;
            long i, j, k, l, m, le, le2;
            for (i = 2; i < 2 * fftFrameSize - 2; i += 2)
            {
                for (j = 0, l = 2, m = 1; l < 2 * fftFrameSize; l <<= 1, m <<= 1)
                {
                    if ((i & l) != 0) j += fftFrameSize / m;
                }
                if (i < j)
                {
                    tr = fftBuffer[i]; ti = fftBuffer[i + 1];
                    fftBuffer[i] = fftBuffer[j]; fftBuffer[i + 1] = fftBuffer[j + 1];
                    fftBuffer[j] = tr; fftBuffer[j + 1] = ti;
                }
            }
            long max = (long)(Math.Log(fftFrameSize) / Math.Log(2.0) + .5);
            for (k = 0, le = 2; k < max; k++)
            {
                le <<= 1; le2 = le >> 1; ur = 1.0f; ui = 0.0f;
                arg = (float)Math.PI / (le2 >> 1);
                wr = (float)Math.Cos(arg); wi = (float)(sign * Math.Sin(arg));
                for (j = 0; j < le2; j += 2)
                {
                    wa = ur * wr - ui * wi; wb = ur * wi + ui * wr;
                    ur = wa; ui = wb;
                    for (i = j; i < 2 * fftFrameSize; i += le)
                    {
                        tr = fftBuffer[i + le2] * ur - fftBuffer[i + le2 + 1] * ui;
                        ti = fftBuffer[i + le2] * ui + fftBuffer[i + le2 + 1] * ur;
                        fftBuffer[i + le2] = fftBuffer[i] - tr; fftBuffer[i + le2 + 1] = fftBuffer[i + 1] - ti;
                        fftBuffer[i] += tr; fftBuffer[i + 1] += ti;
                    }
                }
            }
        }
    }
}