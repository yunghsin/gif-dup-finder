package com.yunghsin.gifdup;

import android.content.Context;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.BaseAdapter;
import android.widget.CheckBox;
import android.widget.CompoundButton;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;

/**
 * 混合「組標題」與「檔案列」的 ListView 介面。
 */
public class ResultAdapter extends BaseAdapter {

    public interface OnCheckChanged {
        void onChanged();
    }

    private static final int TYPE_HEAD = 0;
    private static final int TYPE_FILE = 1;

    private final Context ctx;
    private final List<Object> rows = new ArrayList<Object>();
    private final OnCheckChanged cb;

    public ResultAdapter(Context c, OnCheckChanged cb) {
        this.ctx = c;
        this.cb = cb;
    }

    public void setData(List<DupGroup> groups) {
        rows.clear();
        for (DupGroup g : groups) {
            rows.add(g);
            rows.addAll(g.members);
        }
        notifyDataSetChanged();
    }

    public void clear() {
        rows.clear();
        notifyDataSetChanged();
    }

    @Override
    public int getCount() { return rows.size(); }

    @Override
    public Object getItem(int position) { return rows.get(position); }

    @Override
    public long getItemId(int position) { return position; }

    @Override
    public int getViewTypeCount() { return 2; }

    @Override
    public int getItemViewType(int position) {
        return rows.get(position) instanceof DupGroup ? TYPE_HEAD : TYPE_FILE;
    }

    @Override
    public boolean isEnabled(int position) {
        return getItemViewType(position) == TYPE_FILE;
    }

    @Override
    public View getView(int position, View convertView, ViewGroup parent) {
        int type = getItemViewType(position);
        LayoutInflater inf = LayoutInflater.from(ctx);
        View v = convertView;
        if (v == null) {
            v = inf.inflate(type == TYPE_HEAD ? R.layout.row_header : R.layout.row_file, parent, false);
        }

        if (type == TYPE_HEAD) {
            DupGroup g = (DupGroup) rows.get(position);
            TextView t = (TextView) v.findViewById(R.id.txtHeader);
            String text = g.kind + " · " + g.members.size() + " 個 · 可省 " + g.sizeText(g.wastedBytes());
            if ("內容近似".equals(g.kind)) text += " · 相似度 " + g.similarity + "%";
            t.setText(text);
            return v;
        }

        GifInfo f = (GifInfo) rows.get(position);
        TextView name = (TextView) v.findViewById(R.id.txtName);
        TextView detail = (TextView) v.findViewById(R.id.txtDetail);
        TextView tag = (TextView) v.findViewById(R.id.txtTag);
        CheckBox chk = (CheckBox) v.findViewById(R.id.chk);

        name.setText(f.displayName);
        detail.setText(f.sizeText() + " · " + f.dimText() + " · " + f.frameText()
                + (f.error != null ? " · " + f.error : ""));

        boolean isFirst = position == 0 || rows.get(position - 1) instanceof DupGroup;
        tag.setText(isFirst ? "保留" : "重複");
        tag.setTextColor(isFirst ? 0xFF2E7D32 : 0xFFC62828);

        chk.setOnCheckedChangeListener(null);
        chk.setChecked(f.checked);
        chk.setTag(position);
        chk.setOnCheckedChangeListener(new CompoundButton.OnCheckedChangeListener() {
            public void onCheckedChanged(CompoundButton buttonView, boolean isChecked) {
                Object tagObj = buttonView.getTag();
                if (!(tagObj instanceof Integer)) return;
                int pos = (Integer) tagObj;
                if (pos < 0 || pos >= rows.size()) return;
                Object o = rows.get(pos);
                if (o instanceof GifInfo) {
                    ((GifInfo) o).checked = isChecked;
                    if (cb != null) cb.onChanged();
                }
            }
        });
        return v;
    }
}
