using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Drawing;
using System.Windows.Forms;

namespace GibddApp
{
    // Одна форма добавления и изменения для всех таблиц
    internal partial class EditForm : Form
    {
        private readonly TableInfo info;
        private readonly int? id;
        private readonly Control[] inputs;

        public EditForm(TableInfo info, int? id)
        {
            this.info = info;
            this.id = id;
            inputs = new Control[info.Fields.Length];

            InitializeComponent();
            Text = (id == null ? "Добавление: " : "Изменение: ") + info.Title;

            DataRow row = null;
            if (id != null)
            {
                DataTable t = Db.Query("SELECT * FROM [" + info.Table + "] WHERE [" + info.Key + "] = ?",
                    Db.P(OleDbType.Integer, id.Value));
                if (t.Rows.Count == 0) throw new InvalidOperationException("Запись не найдена.");
                row = t.Rows[0];
            }

            for (int i = 0; i < info.Fields.Length; i++)
            {
                Field f = info.Fields[i];
                object value = row == null ? DBNull.Value : row[f.Name];
                inputs[i] = CreateInput(f, value);

                string caption = f.Name.StartsWith("Код_") ? f.Name.Substring(4).Replace('_', ' ') : f.Name;
                layout.Controls.Add(new Label { Text = caption + ":", AutoSize = true, Anchor = AnchorStyles.Left }, 0, i);
                layout.Controls.Add(inputs[i], 1, i);
            }

            FitToContent();

            // Значения списков из базы выставляем после привязки данных
            Load += (s, e) =>
            {
                for (int i = 0; i < info.Fields.Length; i++)
                {
                    if (info.Fields[i].LookupSql == null) continue;
                    var box = (ComboBox)inputs[i];
                    object value = row == null ? DBNull.Value : row[info.Fields[i].Name];
                    if (value == DBNull.Value) box.SelectedIndex = -1;
                    else box.SelectedValue = Convert.ToInt32(value);
                }
            };
        }

        // Подгоняем размер окна под подписи и поля, чтобы текст не обрезался
        private void FitToContent()
        {
            layout.Size = layout.PreferredSize;

            int width = Math.Max(layout.Width, btnSave.Width + btnCancel.Width + 8);
            int top = layout.Bottom + 12;
            btnCancel.Location = new Point(layout.Left + width - btnCancel.Width, top);
            btnSave.Location = new Point(btnCancel.Left - btnSave.Width - 8, top);

            ClientSize = new Size(layout.Left + width + 12, btnCancel.Bottom + 12);
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            Save();
        }

        private static Control CreateInput(Field f, object value)
        {
            bool empty = value == DBNull.Value;

            if (f.LookupSql != null)
            {
                return new ComboBox
                {
                    Width = 300,
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    DisplayMember = "Name",
                    ValueMember = "Id",
                    DataSource = Db.Query(f.LookupSql)
                };
            }

            if (f.Choices != null)
            {
                var box = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
                box.Items.AddRange(f.Choices);
                box.SelectedIndex = empty ? 0 : Math.Max(0, Array.IndexOf(f.Choices, value.ToString()));
                return box;
            }

            if (f.Type == OleDbType.Date)
            {
                var picker = new DateTimePicker { Width = 300, ShowCheckBox = !f.Required };
                if (!empty) picker.Value = Convert.ToDateTime(value);
                if (!f.Required) picker.Checked = !empty;
                return picker;
            }

            var text = new TextBox { Width = 300, MaxLength = 255 };
            if (!empty)
            {
                text.Text = f.Type == OleDbType.Currency
                    ? Convert.ToDecimal(value).ToString("0.##")
                    : value.ToString();
            }
            return text;
        }

        // Читает значение из поля ввода; бросает исключение с понятным текстом
        private static object ReadValue(Field f, Control input)
        {
            var picker = input as DateTimePicker;
            if (picker != null)
            {
                if (!f.Required && !picker.Checked) return DBNull.Value;
                return picker.Value.Date;
            }

            var box = input as ComboBox;
            if (box != null)
            {
                object selected = f.LookupSql != null ? box.SelectedValue : box.SelectedItem;
                if (selected == null) throw new ArgumentException("Выберите значение: " + f.Name);
                return selected;
            }

            string s = input.Text.Trim();
            if (s.Length == 0)
            {
                if (f.Required) throw new ArgumentException("Заполните поле: " + f.Name);
                return DBNull.Value;
            }

            if (f.Type == OleDbType.Currency)
            {
                decimal number;
                if (!decimal.TryParse(s, out number) || number < 0 || number > 1000000000)
                    throw new ArgumentException("Введите корректную сумму: " + f.Name);
                return number;
            }
            return s;
        }

        private void Save()
        {
            try
            {
                var names = new List<string>();
                var args = new List<OleDbParameter>();
                var values = new Dictionary<string, object>();

                for (int i = 0; i < info.Fields.Length; i++)
                {
                    Field f = info.Fields[i];
                    values[f.Name] = ReadValue(f, inputs[i]);
                }

                // Дата оплаты нужна только оплаченным нарушениям
                if (values.ContainsKey("Статус оплаты"))
                {
                    if ((string)values["Статус оплаты"] == "Нет") values["Дата оплаты"] = DBNull.Value;
                    else if (values["Дата оплаты"] == DBNull.Value)
                        throw new ArgumentException("Укажите дату оплаты (поставьте галочку).");
                }

                foreach (Field f in info.Fields)
                {
                    names.Add("[" + f.Name + "]");
                    args.Add(Db.P(f.Type, values[f.Name]));
                }

                if (id == null)
                {
                    string marks = "?" + new System.Text.StringBuilder().Insert(0, ", ?", names.Count - 1);
                    Db.Execute("INSERT INTO [" + info.Table + "] (" + string.Join(", ", names) + ") VALUES (" + marks + ")",
                        args.ToArray());
                }
                else
                {
                    args.Add(Db.P(OleDbType.Integer, id.Value));
                    Db.Execute("UPDATE [" + info.Table + "] SET " + string.Join(" = ?, ", names) + " = ? WHERE [" + info.Key + "] = ?",
                        args.ToArray());
                }

                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Проверьте данные", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
