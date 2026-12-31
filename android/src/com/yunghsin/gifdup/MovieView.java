package com.yunghsin.gifdup;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Movie;
import android.os.Handler;
import android.view.View;

/**
 * 播放 GIF 的簡單 View（用 Movie，免第三方函式庫）。
 */
public class MovieView extends View {

    private Movie movie;
    private long startTime;
    private final Handler handler = new Handler();
    private boolean running;

    private final Runnable ticker = new Runnable() {
        public void run() {
            if (!running) return;
            invalidate();
            handler.postDelayed(this, 40);
        }
    };

    public MovieView(Context c) {
        super(c);
        setBackgroundColor(0xFFF2F4F8);
    }

    public void setMovie(Movie m) {
        movie = m;
        startTime = System.currentTimeMillis();
        requestLayout();
        invalidate();
    }

    @Override
    protected void onMeasure(int widthSpec, int heightSpec) {
        int w = MeasureSpec.getSize(widthSpec);
        int h = MeasureSpec.getSize(heightSpec);
        if (movie != null && movie.width() > 0) {
            int mw = movie.width();
            int mh = movie.height();
            float scale = Math.min((float) w / mw, (float) h / mh);
            int vw = Math.max(1, (int) (mw * scale));
            int vh = Math.max(1, (int) (mh * scale));
            setMeasuredDimension(vw, vh);
        } else {
            setMeasuredDimension(w, h);
        }
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        if (movie == null) return;
        long now = System.currentTimeMillis();
        int dur = movie.duration();
        int t = 0;
        if (dur > 0) {
            t = (int) ((now - startTime) % dur);
        }
        movie.setTime(t);
        float scale = Math.min((float) getWidth() / movie.width(),
                (float) getHeight() / movie.height());
        canvas.save();
        canvas.scale(scale, scale);
        movie.draw(canvas, 0, 0);
        canvas.restore();
    }

    @Override
    protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        running = true;
        handler.post(ticker);
    }

    @Override
    protected void onDetachedFromWindow() {
        running = false;
        handler.removeCallbacks(ticker);
        super.onDetachedFromWindow();
    }
}
